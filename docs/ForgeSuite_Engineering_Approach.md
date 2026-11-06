# ForgeSuite — Engineering Approach, Principles & Standards

*For the development team and technical reviewers. It covers how ForgeSuite is being built, the architecture and the reasons for it, which principles and standards we follow, and where the current code falls short.*

> **Baseline:** this assessment reflects the repository as of **19 Oct 2026, end of Phase 0 setup**. "Followed" means it's in the code today. The backend builds cleanly, but **the tests and the migration have not been run yet**, so runtime behavior is unverified.

Related: [Engineering Guide](ForgeSuite_Overview_TechnicalTeam.md) · [Implementation Plan](ForgeSuite_Implementation_Plan.md) · [Database Design](ForgeSuite_Database_Design.md) · [ADRs](adr/README.md)

---

## 1. Project approach

| # | Approach | What it means in practice |
|---|---|---|
| 1 | **Design first, then build** | The scope analysis, implementation plan, database design and ADRs were written before feature code |
| 2 | **One vertical slice at a time** | FlowForge is finished end to end (domain → API → DB → tests) before StockPilot starts |
| 3 | **Phase gates** | Each phase ends with a Definition-of-Done gate; failing a gate means going back, not moving on |
| 4 | **Start simple, evolve on evidence** | Modular monolith now; extract microservices only once boundaries are stable and there's a concrete reason |
| 5 | **Decisions are recorded** | Every significant trade-off gets an ADR (context → decision → consequences → alternatives) |
| 6 | **Real infrastructure in tests** | Integration tests use real SQL Server, never an in-memory fake (ADR-007) |
| 7 | **Honest status** | Docs separate what's *implemented* from what's *planned* |
| 8 | **Docs as code** | Documentation, diagrams (Mermaid) and ADRs live in the repo and are versioned with the code |

---

## 2. Architecture we follow, and why

### 2.1 Overall style: **modular monolith**

```mermaid
flowchart TB
    subgraph HOST["ForgeSuite.Api (single deployable, composition root)"]
        MW["Middleware: correlation ID, ProblemDetails, CORS, health"]
        subgraph MODS["Modules (one class library each)"]
            FF["FlowForge"]
            SP["StockPilot"]
            IH["IncidentHub"]
            DG["DevGate"]
        end
        BB["BuildingBlocks (shared utilities, no module refs)"]
    end
    FF --> DB1[("flowforge schema")]
    SP --> DB2[("stockpilot schema")]
    IH --> DB3[("incidenthub schema")]
    DG --> DB4[("devgate schema")]
    MODS --> BB
```

**Why a modular monolith:**

| Reason | Explanation |
|---|---|
| Lower complexity | One deployable, one process, one database server. There's no network, retry or eventual-consistency handling to build before the business rules exist |
| Fast feedback | One `dotnet run`, one debugger session, atomic transactions inside a module |
| Real boundaries anyway | Each module is its own project with its own schema and DbContext, and architecture tests stop cross-module dependencies |
| Credible path to microservices | Because data ownership and contracts are explicit, a module can later be lifted out behind the gateway |
| Right size for the team | A single developer can't usefully operate 4 services, 4 pipelines and a message broker |

**Alternatives rejected:**

| Alternative | Why not |
|---|---|
| Microservices from day 1 | Pays the cost of distributed systems before the boundaries are proven ("distributed monolith" risk) |
| Classic layered monolith (one project) | No module boundaries; modules would drift into sharing tables |
| 4 projects per module (16+ projects) | Too much ceremony for the current size (ADR-002) |

### 2.2 Inside each module: **Clean Architecture (pragmatic)**

```text
Api ─────────────┐
Infrastructure ──┼──► Application ──► Domain
                 ┘
```

| Layer | Responsibility | Current state |
|---|---|---|
| Domain | Entities, invariants, state machine. No EF Core or ASP.NET | ✅ `BusinessRequest`, `RequestStatus` |
| Application | Use cases, validation, ports (interfaces) | ✅ One class per use case + store ports (`IOrganizationStore`, `IBusinessRequestStore`); approval routing as a Strategy (Core in O1, FlowForge in B1) |
| Infrastructure | EF Core DbContext, configurations, migrations | ✅ `FlowForgeDbContext`, `BusinessRequestConfiguration`, `InitialCreate` |
| Api | Controllers, DTOs, HTTP status codes | ✅ `RequestsController`, `CreateRequestDto`, `RequestResponseDto` |

**Why:** business rules stay testable without HTTP or a database, and infrastructure can change without touching the domain. It's *pragmatic* because we add the Application layer when a use case has real orchestration to do (Phase 1 submit/approve/reject), not as empty pass-through classes.

### 2.3 Data architecture: **schema per module, one database**

- Each module has its own SQL schema, its own DbContext, and its own `__EFMigrationsHistory` table (ADR-003).
- There are **no cross-schema foreign keys**. Cross-module links are ID columns, validated through contracts.
- **Why:** this gives the data ownership of "database per service" without running several database servers.

### 2.4 Integration: **synchronous, in-process contracts first**

- Modules call each other through explicit application contracts (Phase 5), never through each other's tables.
- Messaging and the outbox pattern are added **only when** a reliability or decoupling requirement appears.

---

## 3. Principles

### 3.1 Principles we follow

| Principle | How it shows up in ForgeSuite | Status |
|---|---|---|
| **Separation of Concerns** | Domain / Infrastructure / Api folders; DTOs separate from entities | ✅ Followed |
| **Explicit module boundaries** | One project per module; architecture tests fail on cross-module references | ✅ Followed (tests written, not yet run) |
| **Dependency Rule** (Clean Architecture) | Domain has no EF Core or ASP.NET dependency, enforced by architecture tests | ✅ Followed |
| **Encapsulation / rich domain model** | `BusinessRequest` has private setters; state changes only through `Submit()`, `Approve()` and so on | ✅ Followed |
| **Business rules on the server** | Lifecycle transitions are enforced in the domain, not the UI | ✅ Followed |
| **KISS** | No mediator, repository or generic-framework layers added without a need | ✅ Followed |
| **YAGNI** | Placeholder modules hold only a registration method; no speculative code | ✅ Followed |
| **Fail fast** | Missing connection string throws at startup; warnings are build errors | ✅ Followed |
| **Secure by default** | No secrets in the repo; CORS deny-by-default outside Dev; correlation ID input sanitized; vulnerable packages pinned to patched versions | ✅ Followed |
| **Convention over configuration** | `AddModuleDbContext`, `Add<Module>Module()` and the folder layout are the same for every module | ✅ Followed |
| **Single source of truth for versions** | Central Package Management (`Directory.Packages.props`) | ✅ Followed |
| **Docs as code / decision records** | ADRs and Mermaid diagrams in the repo | ✅ Followed |
| **Test against reality** | Integration tests on real SQL Server (ADR-007) | ✅ Designed (not yet run) |

### 3.2 SOLID

| Principle | Assessment | Status |
|---|---|---|
| **S** (Single Responsibility) | Entities and configurations are focused. Controllers only translate HTTP; use cases orchestrate; the domain decides (fixed in B1) | ✅ Followed |
| **O** (Open/Closed) | New modules plug in through `Add<Module>Module()` without changing existing modules | ✅ Followed |
| **L** (Liskov Substitution) | No inheritance hierarchies yet; nothing to violate | ➖ Not applicable yet |
| **I** (Interface Segregation) | No interfaces defined yet | ➖ Not applicable yet |
| **D** (Dependency Inversion) | Use cases depend on ports (`IBusinessRequestStore`, `IOrganizationDirectory`, `ICurrentUser`), implemented in Infrastructure or another module. Read-only queries still use the DbContext directly, by choice (CQRS-lite) | ✅ Followed |

### 3.3 Principles we are missing or only partly following

| # | Principle / practice | Gap in the current code | Risk | Fix (phase) |
|---|---|---|---|---|
| 1 | **Authentication and authorization** | No auth at all; a hard-coded development actor ID is used | Anyone can call any endpoint; `CreatedBy` is meaningless | ADR-001 → JWT + policies (Phase 1) |
| 2 | **Clean Architecture: Application layer** | ✅ **Fixed** (Phase 1 O1/B1): use-case classes and store ports | — | — |
| 3 | **Explicit domain errors** | ✅ **Fixed** (Phase 1 O1/B1): `DomainRuleViolation/Forbidden/NotFound/ValidationException` → 409/403/404/400 ProblemDetails with a `code` | — | — |
| 4 | **Testable time** | Domain calls `DateTimeOffset.UtcNow` directly | Time-based logic (SLA, expiry) can't be tested deterministically | Inject `TimeProvider` (Phase 1, required before IncidentHub) |
| 5 | **Optimistic concurrency** | ✅ **Fixed** (Phase 1 C, [ADR-004](adr/ADR-004-optimistic-concurrency.md)): `rowversion` on requests, flows and rules; `ETag` on reads, `If-Match` on writes → 412 stale / 428 missing / 409 race at save | — | — |
| 6 | **Auditability** | ✅ **Fixed** (Phase 1 D): `RequestHistory` written by the domain with every change; per-step `DecidedBy`/`DecidedAtUtc`/`Comment`; reject needs a comment | — | — |
| 7 | **DRY validation** | DataAnnotations *and* manual trimming checks in the controller | Rules can drift apart | One validation approach decided in Phase 0/1 |
| 8 | **Observability** | Default console logging only; no structured log sink, metrics or tracing | Hard to diagnose problems outside the IDE | Structured logging + OpenTelemetry (Phase 7, basics in Phase 1) |
| 9 | **Idempotency** | ✅ **Fixed** (Phase 2 P2-3): stock commands require `Idempotency-Key`; the key commits with the command, retries replay the stored response | — | — |
| 10 | **Rate limiting** | Not implemented | External endpoints unprotected | DevGate (Phase 4) |
| 11 | **Production hardening** | No HSTS or security headers; OpenAPI exposed only in Dev (good) | Weaker transport security when deployed | `UseHsts` + headers (Phase 7) |
| 12 | **API versioning** | Routes are unversioned (`/api/requests`) | Breaking changes affect every client | Decide before the frontend (Phase 6) |
| 13 | **Verified tests** | Tests are written but have **not been run** | Unknown failures | Run locally, then rely on CI |
| 14 | **Static analysis / formatting gate** | No analyzer level set; no `dotnet format` check in CI | Style and quality drift | `AnalysisLevel` + format check in CI (Phase 0/1) |
| 15 | **Supply-chain automation** | No Dependabot or CodeQL | New vulnerabilities found late | Enable Dependabot + CodeQL (Phase 0/1) |
| 16 | **Git workflow conventions** | No branching strategy, commit convention or PR template | Inconsistent history | Define a lightweight workflow (Phase 0/1) |
| 17 | **Docs/code consistency** | ✅ **Fixed** (Phase 1 D, ISSUE-005): Title is 200 everywhere via `BusinessRequest.TitleMaxLength`; the DB design now says `datetimeoffset` like the code | — | — |
| 18 | **Containerization** | No Dockerfile or Compose | Setup can't be reproduced off this machine | Phase 7 |

---

## 4. Standards

**Legend:** ✅ Followed · ⚠️ Partial · 🗓️ Planned · ❌ Missing (not yet planned)

### 4.1 API and HTTP

| Standard | Usage in ForgeSuite | Status |
|---|---|---|
| **REST resource-oriented design** | `/api/requests`, `/api/requests/{id}`; actions as sub-resources (`/submit`, `/approve`) | ✅ / 🗓️ actions in Phase 1 |
| **HTTP semantics (RFC 9110)** | 201 + `Location` on create, 404 missing, 400 validation; 409/401/403/429 planned | ⚠️ Partial |
| **Problem Details (RFC 9457)** | `AddProblemDetails`, `UseExceptionHandler`, `UseStatusCodePages`, `ValidationProblem` | ✅ Followed |
| **OpenAPI** (ASP.NET Core 10 built-in generator, OpenAPI 3.1) | `/openapi/v1.json` in Development | ⚠️ No examples or descriptions yet |
| **JSON conventions** | camelCase (web defaults); enums as strings | ✅ Followed |
| **Pagination envelope** | `{ items, page, pageSize, totalCount, totalPages }`, max page size 100 | ✅ Followed |
| **ISO 8601 / UTC timestamps** | `DateTimeOffset`, `*AtUtc` naming | ✅ Followed |
| **Correlation ID** | `X-Correlation-ID` header, sanitized, echoed and logged | ✅ Followed |
| **W3C Trace Context (`traceparent`)** | ASP.NET supports it natively, but we haven't tied it to our correlation ID or exported traces | ⚠️ Partial |
| **Health endpoints (liveness/readiness)** | `/health/live` (no dependencies), `/health/ready` (database) | ✅ Followed |
| **API versioning** | Not defined | ❌ Missing |
| **Idempotency-Key header** | ADR-005: required on stock commands, replay + 422, IETF draft semantics | ✅ Done (Phase 2 P2-3) |
| **Optimistic concurrency (ETag / If-Match)** | ADR-004 | ✅ Done (Phase 1 C) |

### 4.2 .NET and C# code

| Standard | Usage | Status |
|---|---|---|
| **Microsoft C# coding conventions** | File-scoped namespaces, PascalCase, `var` where the type is obvious (`.editorconfig`) | ✅ Followed |
| **Nullable reference types** | Enabled solution-wide | ✅ Followed |
| **Warnings as errors** | `TreatWarningsAsErrors` in `Directory.Build.props` | ✅ Followed |
| **SDK pinning** | `global.json` (10.0.100, latestFeature roll-forward) | ✅ Followed |
| **Central Package Management** | `Directory.Packages.props`, with transitive pinning | ✅ Followed |
| **NuGet vulnerability audit** | Audit enabled; patched `System.Security.Cryptography.Pkcs` 10.0.13 and `Microsoft.OpenApi` 2.7.5 | ✅ Followed |
| **.NET analyzers (`AnalysisLevel`)** | SDK defaults only | ❌ Missing |
| **Options pattern for configuration** | Only CORS and the connection string are read from config, without typed options | ⚠️ Partial |

### 4.3 Data and persistence

| Standard | Usage | Status |
|---|---|---|
| **EF Core code-first migrations** | One migration set per module | ✅ Followed |
| **Schema per module** | `flowforge` schema with its own history table | ✅ Followed |
| **Naming** | Tables PascalCase plural; `PK_`/`IX_` prefixes (EF defaults) | ✅ Followed |
| **No-tracking reads** | `AsNoTracking()` on queries | ✅ Followed |
| **Enums stored as strings** | `HasConversion<string>()` | ✅ Followed |
| **Bounded queries** | Paging capped at 100 | ✅ Followed |
| **Database constraints as a backstop** | Check and unique constraints from the DB design | 🗓️ Planned (StockPilot onward) |
| **Deterministic seed data** | Master data via `HasData` | 🗓️ Planned |

### 4.4 Security

| Standard | Usage | Status |
|---|---|---|
| **OWASP API Security Top 10** | Used as a design checklist (auth, object-level authorization, rate limits, mass assignment through DTOs) | ⚠️ Partial (DTOs only so far) |
| **Twelve-Factor config** | Connection strings from config and environment; `.env.example` only | ✅ Followed |
| **No secrets in the repository** | `.gitignore` covers `.env*`, `secrets.json`; LocalDB uses Windows auth | ✅ Followed |
| **Least-privilege CORS** | Allow-list from config; empty outside Development | ✅ Followed |
| **HTTPS** | `UseHttpsRedirection`; HSTS not configured | ⚠️ Partial |
| **API key hashing (HMAC-SHA256 + pepper)** | ADR-006 | ✅ Built (Phase 4 · P4-1) |
| **Dependabot / CodeQL** | Not configured | ❌ Missing |

### 4.5 Testing

| Standard | Usage | Status |
|---|---|---|
| **Test pyramid** | Unit (domain) → integration (API + SQL) → architecture; E2E later | ✅ Structure in place |
| **Arrange-Act-Assert** | Used in all tests | ✅ Followed |
| **Naming `Method_Scenario_Expected`** | e.g. `Draft_CannotBeApprovedBeforeSubmission` | ✅ Followed |
| **Independent, repeatable tests** | A unique throwaway database per run; tests don't assume an empty table | ✅ Followed |
| **Architecture tests** | NetArchTest boundary rules | ✅ Followed |
| **Coverage reporting** | Not configured | ❌ Missing |
| **Tests executed and passing** | Not run yet | ❌ Pending |

### 4.6 Process, documentation and delivery

| Standard | Usage | Status |
|---|---|---|
| **Architecture Decision Records (Nygard format)** | `docs/adr/`: 002, 003, 007 accepted | ✅ Followed |
| **Diagrams as code (Mermaid)** | Flow, ER, sequence, state and Gantt diagrams | ✅ Followed |
| **Definition of Done** | Per-feature checklist in the Engineering Guide | ✅ Defined |
| **CI on every push / PR** | GitHub Actions: restore → build → test with a SQL Server service container | ✅ Defined (not yet run on GitHub) |
| **EditorConfig** | Root `.editorconfig` | ✅ Followed |
| **Conventional Commits** | Not adopted | ❌ Missing |
| **Branching strategy / PR template** | Not defined | ❌ Missing |
| **Semantic Versioning for releases** | Not defined | 🗓️ Phase 7 |
| **Containerization (Docker / Compose)** | Not started | 🗓️ Phase 7 |
| **License file** | None | ❌ Missing (decide before making the repo public) |

### 4.7 Frontend (planned, Phase 6)

| Standard | Intended usage | Status |
|---|---|---|
| TypeScript `strict` mode | All frontend code | 🗓️ Planned |
| API types generated from OpenAPI | No hand-written contract types | 🗓️ Planned |
| WCAG 2.1 AA | Keyboard navigation, contrast, labels | 🗓️ Planned |
| ESLint + Prettier | Lint and format gates in CI | 🗓️ Planned |

---

## 5. Scorecard

| Area | Followed | Partial | Planned | Missing |
|---|---|---|---|---|
| API and HTTP (13) | 7 | 3 | 2 | 1 |
| .NET and C# (8) | 6 | 1 | 0 | 1 |
| Data and persistence (8) | 6 | 0 | 2 | 0 |
| Security (7) | 3 | 2 | 1 | 1 |
| Testing (7) | 5 | 0 | 0 | 2 |
| Process and delivery (10) | 5 | 0 | 2 | 3 |

---

## 6. Highest-priority gaps

Fix these before or during Phase 1. They affect correctness or security, not just polish.

1. **Write ADR-001 and add authentication.** Remove the hard-coded actor ID and add Creator/Approver policies.
2. ~~**Map domain rule violations to 409.**~~ Done in Phase 1 (O1/B1).
3. ~~**Add `RowVersion` to `BusinessRequest`.**~~ Done in Phase 1 (C, ADR-004), plus ETag/If-Match.
4. ~~**Introduce the Application layer**~~ Done in Phase 1 (O1/B1).
5. **Inject `TimeProvider`** before any time-based logic (needed for IncidentHub SLA).
6. **Run the test suite and the migration locally**, then let CI keep them green.
7. **Quick wins for the pipeline:** Dependabot, CodeQL, an analyzer level, and a `dotnet format` check.
