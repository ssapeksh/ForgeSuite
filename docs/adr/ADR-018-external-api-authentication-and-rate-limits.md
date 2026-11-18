# ADR-018: External API authentication, scopes and rate limits

- **Status:** Accepted
- **Date:** 2026-11-06
- **Context slice:** Phase 4 · P4-2 (`feature/devgate-key-auth`), decisions 1a–9a
- **Relates to:** [ADR-006](ADR-006-api-key-format-and-storage.md) (key format, storage, lifecycle), [ADR-012](ADR-012-user-account-lifecycle.md) (the active-user gate), [ADR-002](ADR-002-module-layout.md) (modules own their data)

## Context

P4-1 issued keys; nothing accepted them yet. External applications now need endpoints they can call with a key, limited to the scopes their client holds and to the request rate of its plan, without weakening anything on `/api`, where every endpoint is gated by the active-user policy (ADR-012).

## Decision

### Two schemes, never interchangeable

- **`ApiKey`** (DevGate's `AuthenticationHandler`) sits beside JWT bearer. It is not the default scheme: only the external policy names it, so `/api` requests never cost a key lookup.
- Controllers marked **`[ExternalApi]`** live under `/external/v1`, in the module that owns the data (decision 1a: StockPilot owns `/external/v1/stock/balances`; DevGate owns only `whoami`).
- One convention, `MapControllers().ApplyAccessGates()`, gives **every controller endpoint exactly one gate**:

  | Endpoint | Gate |
  |---|---|
  | `[ExternalApi]` | `ExternalApi.Policy` (ApiKey scheme only, authenticated) + the `external-client` rate limiter |
  | any other | the active-user policy, as before |

- A bearer token on an external endpoint authenticates nothing (401, `WWW-Authenticate: ApiKey`). A key on `/api` is never read (401, `Bearer`).
- `AccessGateTests` checks the split on every endpoint.

### Accepting a key

- Only the `X-Api-Key` header. Any query value or name starting with `fsk_` gets **400 `api_key.in_query`** ("rotate it"), even when the header is also present.
- **Every request reads the key** in one query: the credential (unique `KeyId` index), its client, the granted scope names and the active plan's limit. There is no cache, so a revoke, an expiry, a deactivated client or a scope change applies to the next request (decision 2a).
- `ApiKeyCheck` decides in this order:

  | Check | Refusal |
  |---|---|
  | key id known | unknown |
  | **secret** (constant time) | wrong secret |
  | not revoked | revoked |
  | not expired (a retiring key is fine within its grace) | expired |
  | client active | client inactive |
  | an active plan | no plan |

  The secret comes second so that a key's state is only ever logged for someone who holds the key.
- **Every refusal is the same 401** with `code api_key.invalid` (decision 3a). The reason goes only to the log: `API key refused: {Reason} (key id {KeyId})`. The log never holds the secret, and holds nothing at all for a malformed key.
- The caller is a principal with `client_id`, `key_id` and `scope` claims and **no `sub`**: it is not a user, and no account is provisioned. DevGate also sets an `ExternalCaller` request feature for the rate limiter and `whoami`.
- `LastUsedAtUtc` is written by a guarded `UPDATE`, at most once a minute per key (decision 8a). It bumps the key's row version, so an admin revoking in that same instant gets a 409 and retries.

### Scopes

- `[RequireScope("stock.read")]` adds a `ScopeRequirement` through `IAuthorizationRequirementData`. It deliberately isn't an `[Authorize]`, because a bare `[Authorize]` pulls in the default policy, which is the active-user gate.
- `ScopeHandler` only accepts the claim on the `ApiKey` identity. Keycloak tokens carry a `scope` claim of their own.
- Missing scope: **403 `scope.missing`** with `requiredScopes`. That is the endpoint's own requirement, so naming it reveals nothing about the key.
- A retired scope still counts if it is already granted (as in P4-1).
- The scope names live in BuildingBlocks (`ExternalScopes`) so any module can ask for them.

### Rate limits

- ASP.NET Core's rate limiter (`Microsoft.AspNetCore.RateLimiting`, MIT, in the shared framework) runs **after authorization**, because it needs the client.
- The partition key is **client + limit** (decision 4a). All of a client's keys share one counter, so rotating doesn't double the allowance, and a plan change starts a fresh counter on the next request (idle counters are dropped).

  | Plan | Policy | Limiter |
  |---|---|---|
  | Free | BASIC | fixed window, 60 per 60 s |
  | Standard | STANDARD | sliding window, 600 per 60 s, 6 × 10 s segments |
  | Enterprise | PREMIUM | token bucket: holds 3000, refilled 50 per second (if the limit doesn't divide into seconds: 1 token every window ÷ limit) |

- **No queueing** (decision 5a). Over the limit: **429 `rate_limit.exceeded`** with `Retry-After` in whole seconds, rounded up, at least 1.
  - Fixed window: .NET reports a whole window, an upper bound.
  - Token bucket: .NET reports the next refill.
  - Sliding window: .NET reports nothing, so we send one segment.

  `ClientRateLimitsTests` pins this behaviour.
- **Per instance, in memory**: the counters reset on restart, and with N instances a client gets N × its limit. That is accepted for a single-instance deployment. Redis (or the gateway) is the fix when there are more.
- Requests with bad keys are refused before the limiter, so they aren't limited here (decision 6a). Malformed keys never reach the database, and an unknown key costs one index seek. Per-IP limits belong at the gateway (Phase 7).
- The monthly quota is still reported, not enforced (Phase 4 decision 9a).

### Contract

- External DTOs are their own types, versioned by the `/external/v1` path. Stock balances use business keys (SKU, warehouse code) and show **available** only, for active products in active warehouses (decision 9a).
- [ExternalApi] sets the ApiExplorer group name `external`: those endpoints are listed only in `/openapi/external.json` (with the `ApiKey` security scheme and the 400/401/403/429 answers), never in the web app's `v1` document or its committed snapshot (decision 7a).

### Usage (amendment 2026-11-06, P4-3, decisions 1a–9a)

- **Captured** by a middleware placed before `UseAuthentication`, so it wraps authentication, authorization and the rate limiter and sees 403 and 429 answers too.
  - It records only calls with an **accepted key**. A 401 or a key in the URL (400) has no caller, and recording 401s by key id would let anyone who knows a key id inflate that client's usage.
  - Each row holds the client, the credential, the method, the **route template** (never the raw URL or query string), the status, the duration and the units.
- **Units:** 1 for every served call whatever its status; **0 for a 429**. Reports show the 429s separately.
- **Written in batches** (decision 2a), off the request path:
  - a bounded in-memory channel (10,000 per instance) feeds a background writer;
  - each batch is 500 records, or whatever arrived within 2 s of the first one;
  - a full buffer **drops and counts** the record instead of waiting, and a batch that fails twice is dropped and counted too;
  - shutdown writes what is in hand, with a 5 s budget.

  Usage is **telemetry, not billing**: a crash can lose the last seconds.
- **Reports**, grouped in SQL over the raw rows (no rollup yet), by UTC day with zero days filled in:
  - admins: `GET /api/clients/{id}/usage` (default 30 days, at most 90; plus the top routes and the month against the quota);
  - a client: `GET /external/v1/usage` with the `usage.read` scope.

  The quota month is the calendar month in **UTC**. Going over the quota is reported (with a percentage), not refused.
- **Retention:** a periodic job (ADR-016) deletes rows older than `DevGate:UsageRetentionDays` (90), hourly, in batches of 5,000.
- **Found while building it (ISSUE-069):** a call refused by **authorization** (403 `scope.missing`) never reaches the rate limiter, so those refusals aren't limited. Like bad keys (decision 6a), each costs one key lookup; it is accepted for now.

### Per-IP limits at the gateway (amendment 2026-11-18, P7-2, [ADR-020](ADR-020-gateway-one-origin-security-headers.md))
- In the Demo stack the gateway limits `/external/*` **per client IP address**: a fixed window, 120 calls a minute by default (`RateLimits:ExternalPerIp`), 429 with `Retry-After`. It counts every call, including ones with **bad or missing keys** and 403s, which this ADR's per-client limits can't see (decision 6a, ISSUE-069). Those are refused at the gateway, before the API looks up a key.
- The two layers complement each other: per-IP (gateway, anyone) and per-client plan (API, by key).
- Behind Docker Desktop's NAT every caller on the host shares one address, so locally the per-IP limit acts as one shared limit. In a real deployment the gateway sees real client addresses.

## Consequences

- A new endpoint is gated whichever way it's marked, and can't carry both gates or neither (a test fails).
- Revocation is instant, at the cost of one indexed query per external call. A short cache would be the first optimisation, and it would delay revocation by its lifetime.
- External callers can't learn why a key was refused. Integrators ask an admin, who sees the key's status (and, after P4-3, its usage).
- Limits are honest only with one API instance; ADR-016 already assumes a single instance for background jobs.

## Alternatives considered

- **DevGate hosts every external endpoint through module contracts** (1b): DevGate would have to know every module's data. **Internal endpoints accept both schemes** (1c): partners would be tied to the web app's contract and its roles.
- **Caching keys for 30–60 s** (2b): faster, but a revoked key keeps working that long.
- **Distinct 401 reasons** (3b): friendlier, but tells whoever holds a stolen key whether it still might work after a fix.
- **A counter per key** (4b): rotating would double a client's limit during the grace period.
- **Queueing over-limit requests** (5b): hides the limit and holds connections open.
- **A per-IP limiter now** (6b): behind a proxy every caller shares one IP until forwarded headers are configured (Phase 7).
- **One OpenAPI document** (7b): the web app's generated types would gain partner endpoints.
- **OAuth client credentials via Keycloak**: see ADR-006; DevGate's own keys give instant revocation and per-client limits and usage.
