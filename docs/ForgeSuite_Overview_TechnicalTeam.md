# ForgeSuite — Engineering Guide

*For developers building ForgeSuite: goals, stack, structure, conventions, scope by module, and known limitations.*

See also: [Implementation Plan & Diagrams](ForgeSuite_Implementation_Plan.md) · [Backend README](../backend/README.md) · [ADRs](adr/README.md)

---

## 1. Engineering goals

1. **Business rules live in the domain.** Never rely on the UI or the controllers alone to enforce them.
2. **Every invariant has a test.** Use unit tests for rules and integration tests against real SQL Server for transactions and concurrency.
3. **Module boundaries are enforced, not just agreed.** Architecture tests fail the build when a boundary is broken.
4. **One vertical slice at a time.** Don't start StockPilot until FlowForge passes Gate 1.
5. **Be able to explain every class.** If a pattern can't be justified, leave it out.

---

## 2. Technology stack

| Concern | Technology | Notes |
|---|---|---|
| Runtime | .NET 10 SDK, C# | Pin it in `global.json`; check with `dotnet --info` |
| Web | ASP.NET Core 10 Web API | Minimal APIs vs controllers: decide in Phase 0 and stay consistent |
| Validation | Built-in .NET 10 validation or FluentValidation | Decide in Phase 0; errors return ProblemDetails |
| ORM | EF Core 10 | One DbContext per module, `AsNoTracking()` for reads |
| Database | SQL Server (LocalDB for dev on Windows, container for CI and Docker) | One schema per module |
| Auth | JWT bearer (humans) from Keycloak (OIDC, Auth Code + PKCE), custom ApiKey scheme (external clients) | Local Keycloak + Mailpit in Docker for dev (ADR-011) |
| Rate limiting | `Microsoft.AspNetCore.RateLimiting` | Partitioned by API client |
| Time | `TimeProvider` | Never call `DateTime.UtcNow` directly in domain code |
| Testing | xUnit, `WebApplicationFactory`, Testcontainers.MsSql | No EF in-memory provider for persistence tests |
| Architecture tests | NetArchTest (or equivalent) | Enforces module and layer boundaries |
| Frontend | Vite, React, TypeScript, TanStack Query | API types generated from OpenAPI |
| Frontend tests | Vitest, Playwright (later) | |
| Containers | Docker, Docker Compose | api, web, sqlserver, optional gateway |
| Gateway | YARP | Optional until a module is extracted |
| CI | GitHub Actions | Linux runners, so no LocalDB there |

---

## 3. Solution structure

```text
ForgeSuite/
├── backend/
│   ├── ForgeSuite.sln
│   ├── global.json, Directory.Build.props, Directory.Packages.props
│   ├── src/
│   │   ├── ForgeSuite.Api/              # Composition root, middleware, auth, module registration
│   │   ├── BuildingBlocks/              # PagedResult, Paging, CorrelationId, AddModuleDbContext
│   │   └── Modules/
│   │       ├── FlowForge/               # One project per module; Domain/ Application/ Infrastructure/ Api/ folders
│   │       ├── StockPilot/
│   │       ├── IncidentHub/
│   │       └── DevGate/
│   └── tests/
│       ├── FlowForge.UnitTests/ (more per module later)
│       ├── ForgeSuite.IntegrationTests/ # Real SQL Server: LocalDB locally, service container in CI (ADR-007)
│       └── ForgeSuite.ArchitectureTests/
├── frontend/                            # forgesuite-web (Phase 6)
├── deploy/{docker,gateway}/             # Phase 7
├── docs/ (+ docs/adr/)
└── .github/workflows/ci.yml
```

**Dependency rule:** `Api → Application → Domain` and `Infrastructure → Application → Domain`. The Domain layer has no references to EF Core or ASP.NET. A module never references another module's Domain or Infrastructure, only its published contracts.

---

## 4. Conventions

### API
- Routes are resource-oriented: `/api/{resource}`. State changes are action sub-resources: `/api/requests/{id}/approve`.
- Return DTOs only, never EF entities.
- Errors are always `ProblemDetails`. Validation errors use `ValidationProblemDetails`.
- Pagination: `?page=1&pageSize=20`, with a maximum `pageSize` of 100. The response is `{ items, page, pageSize, totalCount }`.
- Concurrency ([ADR-004](adr/ADR-004-optimistic-concurrency.md)): return the `ETag` (RowVersion) on GET and responses to changes; require `If-Match` on edits (`PUT`), accept it on actions. A stale `If-Match` returns `412`, a missing required one `428`, and a race caught when saving `409`.
- Idempotency: stock commands require an `Idempotency-Key` header.

### Status codes

| Code | Use |
|---|---|
| 200 / 201 / 204 | Success, created (with `Location` header), or no body |
| 400 | Validation failure |
| 401 / 403 | Not authenticated / not permitted |
| 404 | Missing, or not visible to the caller |
| 409 | Invalid state transition, or a concurrency race caught when saving |
| 412 | `If-Match` no longer matches (someone changed it since you read it) |
| 428 | `If-Match` required but missing |
| 422 | Idempotency key reused with a different payload |
| 429 | Rate limit exceeded |

### Data
- Schemas: `flowforge`, `stockpilot`, `incidenthub`, `devgate`.
- Each module has its own `__EFMigrationsHistory` table in its own schema.
- All timestamps are UTC with a `*AtUtc` suffix.
- Every contested aggregate has a `RowVersion`.
- Add indexes for every filter and sort column exposed by the API.

### Logging and security
- Use structured logging with a correlation ID on every request.
- Never log API keys, tokens, passwords, or request bodies that contain sensitive data.
- Secrets go in user-secrets (dev) or environment variables, never in `appsettings*.json`.
- CORS is restricted to the configured frontend origins.

---

## 5. Scope by module

### FlowForge
- Lifecycle: `Draft → PendingApproval → Approved | Rejected` (terminal).
- Endpoints: create, get, list, update draft, submit, approve, reject.
- Rules:
  - Only the creator edits or submits.
  - Only an Approver who is not the creator decides.
  - A comment is required on reject.
- `RequestHistory` row for every transition.

### StockPilot
- Entities: Product (with reorder threshold), Warehouse, InventoryBalance (`OnHand`, `Reserved`, `RowVersion`), StockMovement, StockReservation.
- Operations: receipt, issue, adjustment, transfer, reserve, release, consume, plus automatic expiry.
- Invariants:
  - `Available = OnHand − Reserved ≥ 0`.
  - Quantities are greater than 0.
  - A transfer's source and destination must differ.
  - Every balance change writes exactly one movement row per affected balance.

### IncidentHub
- Lifecycle: `New → Assigned → InProgress → Resolved → Closed`. Reassignment is allowed; reopening is an ADR decision.
- SLA: 24/7 response and resolution targets per priority/category. "Response" is met by the first assignment (confirm in ADR).
- Escalation: an `EscalationRecord` created by a hosted service on a configurable interval. A unique index on `(IncidentId, TargetType, Stage)` keeps it idempotent.

### DevGate
- Key format `fsk_{keyId}_{secret}`, using 256-bit random secrets from `RandomNumberGenerator`.
- Storage: `keyId` (indexed) and `HMAC-SHA256(secret, pepper)`, compared in constant time.
- Lifecycle: issue (plaintext shown once), revoke, rotate (configurable grace period), expiry.
- Scopes are checked by authorization policies. Rate limits are partitioned per client and return 429 with `Retry-After`.
- Usage is recorded through a buffered background writer and contains no credentials or payloads.

### Cross-module (Phase 5)
- When a request is approved, FlowForge calls the StockPilot `ReserveStock` contract, using the request ID as the idempotency key.
- If the reservation fails, an IncidentHub incident is created and the request stays `PendingApproval`.

---

## 6. Getting started

Run these from `backend/`. Full details are in the [backend README](../backend/README.md).

```powershell
dotnet restore ForgeSuite.sln
dotnet build ForgeSuite.sln
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet ef database update --context FlowForgeDbContext --project src/Modules/FlowForge --startup-project src/ForgeSuite.Api
dotnet run --project src/ForgeSuite.Api
dotnet test ForgeSuite.sln
```

Prerequisites: .NET 10 SDK, SQL Server LocalDB (Windows), and `dotnet-ef` 10.x. Docker Desktop is needed only later, for Compose.

---

## 7. Definition of Done (per feature)

- [ ] Rule documented (README or ADR)
- [ ] Enforced in domain/application code
- [ ] Input validation, with ProblemDetails on failure
- [ ] Correct status codes
- [ ] Transaction and concurrency behavior verified on SQL Server
- [ ] Unit tests for the rules, integration tests for the HTTP and database paths
- [ ] Authorization enforced
- [ ] No secrets in logs
- [ ] OpenAPI and README updated
- [ ] CI green

---

## 8. Future scope (engineering)

- Split module folders into separate projects once a boundary needs compile-time enforcement beyond the architecture tests.
- Extract StockPilot or DevGate as standalone services behind YARP, with their own database and migrations.
- Async integration events with outbox/inbox, versioned schemas, and idempotent consumers.
- A Redis-backed distributed rate limiter and caching.
- OpenTelemetry traces and metrics, with dashboards.
- Multi-step and delegated approvals, configurable workflow definitions.
- Business-hours SLA calendars and SLA pause states.
- Playwright end-to-end tests, plus contract tests between modules after extraction.
- Cloud deployment: managed secrets, health-check-based rollout, migration rollback strategy.

---

## 9. Current limitations

### Codebase status

| Item | Status |
|---|---|
| FlowForge create / get / list | In starter, not yet verified locally |
| 5 domain unit tests | In starter, not yet run |
| Initial migration | Not generated |
| Update / submit / approve / reject endpoints | Not implemented |
| Authentication | Development actor ID placeholder, must be removed |
| Audit history, integration tests | Not implemented |
| StockPilot, IncidentHub, DevGate | Not started |
| Frontend, Docker, CI, gateway | Not started |
| Starter layout | Single `FlowForge.Api` project, not yet the modular target layout |

### Known design limitations (v1)
- **Rate limiting** is in-memory, so it's wrong with more than one API instance.
- **Background services** (SLA checker, reservation expiry) need DB-level idempotency to stay correct across multiple instances; this relies on unique constraints.
- **LocalDB is Windows-only.** CI and Docker must use the SQL Server Linux container, and connection strings differ per environment.
- **No message broker.** Cross-module calls are synchronous and in-process, so a failure has to be handled inline.
- **Single deployable.** Modules can't be scaled or deployed independently.
- **24/7 SLA only.** There's no business calendar or pause.
- **Single-step approvals.** No resubmission after rejection.

### Open decisions (block Phase 0)
1. Minimal APIs vs controllers.
2. Validation library.
3. Identity setup for local development and the frontend auth flow (BFF with cookies vs bearer tokens).
4. Whether incidents can be reopened, and what event satisfies the SLA response target.
5. Whether Order/OrderLine is in scope for StockPilot.
