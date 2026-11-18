# ForgeSuite: a ten-minute demo

A script for showing ForgeSuite live or recording it. It follows one week at a small company: someone needs equipment, stock runs short, the support team works an incident, and a partner reads stock levels through the API. Every step is something the end-to-end suite also does automatically (`e2e/tests`).

**Before you start:** a fresh stack (`docker compose -f deploy\docker\compose.yml down -v`, then `up -d --build`), [README › Try it](../README.md#try-it-about-10-minutes-the-first-time). Use **separate browser profiles** (or one normal and one private window) for different people: Keycloak remembers who signed in. Password for everyone: `ForgeSuite-Demo-1`.

| Time | Who | Do | What it shows |
|---|---|---|---|
| 0:00 | — | Open https://localhost:8443 | One address for everything: the gateway serves the app, the API and the sign-in (ADR-020). The four modules on the home page |
| 0:30 | grace | *Sign in* → Keycloak's page → **Inventory › Stock** → *Receive* 5 of `LAP-001` into `WH-PUN` | Sign-in is Keycloak (OIDC with PKCE). Stock is a ledger: every movement is a line, and balances can't go negative (ADR-015) |
| 1:30 | alice | **Requests › New request**: *Stock*, line `LAP-001` × 2 in `WH-PUN` (watch the availability hint), *Save and submit* | A request routes itself up alice's reporting line to her manager, from the organisation chart, not a role (ADR-009, ADR-010) |
| 2:30 | bob | **Requests › Waiting for me** → the request → *Approve* with a comment | Final approval **reserves the stock**, all or nothing: across modules, through a contract (ADR-008). The history names everyone |
| 3:15 | grace | **Stock** (reserved 2) → **Reservations** | The reservation the approval made; open it for its ledger lines |
| 3:45 | alice, bob | A second stock request for 50 → bob approves | Not enough stock: the approval is refused, the short line is shown, and **an incident is reported automatically** (link in the dialog) |
| 5:00 | ivan | **Incidents** → that incident → *Triage* (P2), *Assign* → Heidi | SLA deadlines from policies; support queues (Overdue, Near deadline) |
| 5:45 | heidi | *Start work*, comment, *Resolve* with what fixed it | One timeline per incident, by name. Deadlines tick in the badge (ADR-017) |
| 6:30 | admin | **Admin › Approval flows** → *New flow* with two steps; **Rules** → large purchases go to it | Configurable approvals: versioned flows, first-match rules on department, type, amount and priority |
| 7:30 | admin | **Admin › API clients** → *Register client* → scope `stock.read` → *Issue key* (shown once) | Keys are stored as HMAC with a pepper and shown exactly once (ADR-006) |
| 8:15 | — | In a terminal: `curl.exe -k -H "X-Api-Key: <key>" https://localhost:8443/external/v1/stock/balances` | The partner API; per-client rate limits (ADR-018) and per-IP limits at the gateway |
| 8:45 | admin | Back on the client: **Usage** tab, then **Keys** → *Revoke* → the same `curl` gets **401** | Usage within seconds; revoking takes effect on the next call |
| 9:15 | anyone | Home → *Register*: open the email in **Mailpit** (http://localhost:8125), set a password | Self-registration with email verification; then "awaiting approval" until an admin approves in **Admin › Registrations** (ADR-012) |
| 10:00 | — | Close on the README's Quality table | 682 backend, 185 component and 30 end-to-end tests, run in CI on every push |

**If something goes wrong:** `docker compose -f deploy\docker\compose.yml logs -f gateway api` (JSON lines with a correlation id; every response carries `X-Correlation-ID`).

**Talking points for questions:**
- *Why a modular monolith?* One deployment and one transaction where needed. Modules only meet through contracts, which tests enforce, so extracting one later is a gateway route, not a rewrite (ADR-002).
- *What happens when two people approve at once?* Row versions turn the second into a 409. Stock commands accept an `Idempotency-Key`, so a retry never counts twice (ADR-004, ADR-005).
- *Is it production-ready?* No, deliberately. The [Phase 7 review](gates/Phase-7-Delivery.md) lists what's missing (BFF, production Keycloak, real certificates, a secret store, backups).
