# ForgeSuite — Technical Stakeholder Brief

*For architects, engineering managers, tech leads, and technical interviewers who need the architecture, the decisions, and the risks, but not the implementation detail.*

---

## 1. Project goals

| Goal | How it is demonstrated |
|---|---|
| Sound domain modeling | Explicit state machines and invariants enforced on the server (workflow transitions, stock never negative or oversold) |
| Pragmatic architecture | A modular monolith with enforced boundaries and a documented path to microservices |
| Data integrity under concurrency | Row-version optimistic concurrency, atomic transactions, idempotent commands |
| Security by design | Server-side authorization, hashed API keys, scopes, rate limiting, no secrets in logs |
| Verifiable quality | Unit and integration tests against real SQL Server (not in-memory), CI on every push |
| Explainable decisions | Architecture Decision Records (ADRs) for every significant trade-off |

---

## 2. Technology stack

| Layer | Choice | Rationale |
|---|---|---|
| Backend | C#, ASP.NET Core 10 Web API | Current LTS-track .NET; strong enterprise adoption |
| Persistence | EF Core + SQL Server | Relational integrity, transactions, row-version concurrency |
| Frontend | React + TypeScript | Typed API contracts, broad ecosystem |
| API contract | REST + OpenAPI | Self-documenting; TypeScript client types generated from the spec |
| Testing | xUnit, ASP.NET Core test host, Testcontainers | Real-database tests for transaction and concurrency behavior |
| Delivery | Docker Compose, GitHub Actions | Reproducible environment, automated quality gates |
| Gateway | YARP (optional until extraction) | Routing seam for future service extraction |

---

## 3. Architecture

```mermaid
flowchart LR
    UI["React SPA"] --> GW["YARP gateway (optional)"]
    EXT["External clients"] -->|"API key"| GW
    GW --> HOST["ForgeSuite.Api<br/>composition root"]
    HOST --> FF["FlowForge"]
    HOST --> SP["StockPilot"]
    HOST --> IH["IncidentHub"]
    HOST --> DG["DevGate"]
    FF -->|"contract"| SP
    SP -->|"contract"| IH
    FF --> DB1[("flowforge schema")]
    SP --> DB2[("stockpilot schema")]
    IH --> DB3[("incidenthub schema")]
    DG --> DB4[("devgate schema")]
```

**Key principles**
- **Modular monolith first.** One deployable unit, with each module owning its own schema and migrations.
- **No cross-module table access.** Modules interact only through application contracts.
- **Synchronous integration first.** Asynchronous messaging and the outbox pattern are added only when there's a concrete reliability requirement.
- **Extraction-ready.** Because data ownership and contracts are explicit, a module can later become a separate service without redesign.

---

## 4. Key architectural decisions (ADRs)

| # | Decision | Status |
|---|---|---|
| 001 | Identity: JWT bearer with Creator / Approver / Admin roles; creators cannot approve their own requests | To be finalized in Phase 0 |
| 002 | Module layout: folders per module plus architecture tests, splitting into projects later if needed | To be finalized in Phase 0 |
| 003 | One DbContext and SQL schema per module, each with its own migrations history | To be finalized in Phase 0 |
| 004 | Optimistic concurrency via RowVersion, ETag and If-Match; stale 412, race 409 | Accepted |
| 005 | `Idempotency-Key` header for stock commands, with stored response replay | Accepted |
| 006 | API key format `prefix_keyId_secret`, stored as HMAC-SHA256 with a server-side pepper | Planned |
| 007 | Integration tests on SQL Server via Testcontainers | To be finalized in Phase 0 |
| 008 | Reference cross-module scenario: approval → stock reservation → incident on failure | Planned |

---

## 5. Target audience

- **Primary:** technical reviewers evaluating engineering capability (interviewers, hiring managers, architects).
- **Product users (simulated):** requesters, approvers, warehouse operators, support engineers, administrators, and external API consumers.

---

## 6. Scope (v1)

**In scope**
- FlowForge: single-step approval lifecycle, role-based authorization, audit history.
- StockPilot: products, warehouses, balances, receipts, issues, adjustments, transfers, and reservations (reserve, release, consume, expire), plus an oversell-safe concurrency model.
- IncidentHub: lifecycle, assignment, 24/7 SLA deadlines, overdue detection, idempotent background escalation.
- DevGate: client registration, key lifecycle (issue, revoke, rotate), scopes, per-client rate limiting, usage tracking.
- One end-to-end cross-module scenario.
- React UI, Docker Compose, a CI pipeline, and OpenAPI documentation.

**Explicitly out of scope (v1)**
- Microservice extraction, a message broker, multi-tenancy, business-hours SLA, cloud deployment, SMS. (Multi-step approvals moved *into* scope on 2026-10-19, ADR-010; self-registration and account emails on 2026-10-20, ADR-011.)

---

## 7. Roadmap and quality gates

| Phase | Weeks | Exit gate |
|---|---|---|
| 0 Foundations | 0.5 | Starter builds, ADRs 001/002/003/007 written, CI skeleton green |
| 1 FlowForge | 1–2 | State machine and authorization proven by integration tests |
| 2 StockPilot | 3–4 | Parallel-reservation test proves no oversell; every change produces a movement record |
| 3/4 IncidentHub + DevGate | 5–6 | Idempotent escalation; key lifecycle and 429 behavior tested |
| 5 Integration | 6 | Cross-module scenario including its failure path |
| 6 Frontend | 7 | All module screens with loading, empty, and error states |
| 7 Delivery | 8 | Single-command Docker startup, full CI, documentation and demo |

---

## 8. Future scope

- Extract StockPilot or DevGate first; they have the clearest boundaries and independent scaling needs.
- Asynchronous events (`RequestApproved`, `StockReservationFailed`, `IncidentEscalated`) with an outbox/inbox and versioned schemas.
- A distributed rate limiter (Redis) once there are multiple instances.
- OpenTelemetry metrics and distributed tracing.
- Multi-step and delegated approvals, configurable workflows.
- Business-hours SLA calendars and SLA pausing.
- Cloud deployment with managed secrets, blue/green rollout, and migration rollback.

---

## 9. Current limitations and risks

**Current state (honest status)**
- Only the FlowForge starter exists: create, get, and list endpoints, a domain entity, and 5 unit tests.
- It hasn't yet been built or run in the target environment, and no migration has been generated.
- Authentication is a development placeholder.
- StockPilot, IncidentHub, DevGate, the frontend, Docker, and CI don't exist yet.

**Design limitations (accepted for v1)**
- The rate limiter is in-memory, so it's correct only with a single instance.
- A single deployable means modules cannot scale or deploy independently.
- The shared SQL Server instance is a common point of failure (ownership is still separated by schema).
- The gateway adds little value until a module is extracted.

**Delivery risks**

| Risk | Mitigation |
|---|---|
| The timeline is optimistic (4 weeks originally, about 8 planned) | Strict MoSCoW priorities; Could-have items get cut first |
| Concurrency correctness may not actually be proven | Real SQL Server integration tests that run in parallel |
| Over-engineering the project layout | Start with folders plus architecture tests |
| The identity decision blocks Week 1 | ADR-001 is the first deliverable |
