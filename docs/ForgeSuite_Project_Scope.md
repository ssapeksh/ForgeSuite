# ForgeSuite — Complete Project Documentation

**Purpose:** A portfolio-quality enterprise operations platform demonstrating modern .NET engineering, frontend development, data modeling, testing, integration, deployment, and an evolutionary path from a modular monolith to microservices.

## 1. Executive Summary

ForgeSuite contains four connected business modules:

1. **FlowForge** — Workflow and Approval Service
2. **StockPilot** — Inventory and Order Service
3. **IncidentHub** — Incident and SLA Service
4. **DevGate** — API Key and Usage Service

The project begins as a modular monolith with clear module boundaries. Once each module is stable and its ownership is explicit, modules can be extracted into independently deployable services. This avoids premature distributed-system complexity while preserving a credible microservices path.

### Target outcomes

- Design REST APIs using ASP.NET Core 10 Web API and C#.
- Apply SOLID and Clean Architecture pragmatically.
- Model domain rules and enforce valid state transitions.
- Persist data with EF Core and SQL Server.
- Write unit and integration tests with xUnit.
- Build a React + TypeScript frontend.
- Implement API security, authorization, API keys, and rate limiting.
- Containerize with Docker and automate checks with GitHub Actions.
- Integrate through a gateway/reverse proxy such as YARP.
- Explain architectural decisions and trade-offs in interviews.

## 2. Technology Stack

| Area | Technology | Role |
|---|---|---|
| Backend | C#, ASP.NET Core 10 Web API | APIs and application logic |
| ORM | Entity Framework Core | Persistence |
| Database | Microsoft SQL Server | Relational storage |
| Frontend | React + TypeScript | User interface |
| API contract | REST + OpenAPI | Integration and documentation |
| Testing | xUnit; integration-test host | Automated verification |
| Containers | Docker / Docker Compose | Repeatable local setup |
| CI/CD | GitHub Actions | Build, test, and later publish/deploy |
| Gateway | YARP or similar reverse proxy | Routing and future service extraction |
| Version control | Git + GitHub | Source control and portfolio |

Use compatible .NET 10 package versions and verify the SDK and package versions during restore/build.

## 3. Architecture

### Stage 1: Modular monolith

Suggested target structure:

```text
ForgeSuite/
├── ForgeSuite.sln
├── src/
│   ├── ForgeSuite.Api/                 # Composition root / HTTP entry point
│   ├── Modules/
│   │   ├── FlowForge/{Domain,Application,Infrastructure,Api}/
│   │   ├── StockPilot/{Domain,Application,Infrastructure,Api}/
│   │   ├── IncidentHub/{Domain,Application,Infrastructure,Api}/
│   │   └── DevGate/{Domain,Application,Infrastructure,Api}/
│   └── BuildingBlocks/
├── tests/
│   ├── FlowForge.UnitTests/
│   ├── StockPilot.UnitTests/
│   ├── IncidentHub.UnitTests/
│   ├── DevGate.UnitTests/
│   └── ForgeSuite.IntegrationTests/
├── frontend/forgesuite-web/
├── deploy/{docker,gateway}/
├── docs/
└── README.md
```

This is the **target architecture**, not a claim that all projects/folders already exist in the current starter ZIP. Start from the existing FlowForge starter and refactor incrementally.

### Layer responsibilities

- **Domain:** Entities, value objects, enums, and business invariants. No dependency on HTTP or EF Core.
- **Application:** Use cases, validation, and abstractions used by application workflows.
- **Infrastructure:** EF Core, database access, and external integrations.
- **API:** HTTP endpoints, request/response DTOs, authentication/authorization integration, and status codes.
- **BuildingBlocks:** Small, stable cross-cutting utilities only. Avoid turning this into a generic framework.

Preferred dependency direction:

```text
API ───────────────┐
Infrastructure ────┼──> Application ───> Domain
                   ┘
```

### Module ownership

- **FlowForge** owns requests, approvals, and workflow history.
- **StockPilot** owns products, warehouses, inventory balances, reservations, and stock movements.
- **IncidentHub** owns incidents, assignments, SLA policies, and escalations.
- **DevGate** owns external API clients, credential metadata, scopes, subscriptions, and usage records.

Modules must not update one another's tables directly. Use application contracts, APIs, or later versioned events.

### Stage 2: Microservice extraction

When the boundaries are stable:

1. Define a stable API/event contract for the module.
2. Move it to its own deployable ASP.NET Core service.
3. Give it ownership of its data and migrations.
4. Route requests through the gateway.
5. Replace in-process calls with HTTP or messaging when needed.
6. Add timeouts, safe retries, idempotency, correlation IDs, and observability.
7. Test partial failures and independent deployment.

A shared SQL Server instance can be used during development, but ownership should remain explicit. “Database per service” is primarily a data-ownership rule; it does not require separate database servers.

## 4. FlowForge — Workflow and Approval Service

### Purpose

Manage business requests through a controlled approval lifecycle. This is the first module to build and establishes patterns for APIs, domain rules, persistence, and tests.

### Proposed `BusinessRequest` fields

| Field | Meaning |
|---|---|
| `Id` | Unique identifier |
| `Title` | Short request title (up to 200 characters) |
| `Description` | Request details |
| `Status` | Current lifecycle state |
| `CreatedBy` | Creator identifier |
| `CreatedAtUtc` | Creation timestamp |
| `UpdatedAtUtc` | Last update timestamp |
| `SubmittedAtUtc` | Submission timestamp |
| Decision per approval step | Who decided, when, and the comment (required on reject); see `RequestApprovalSteps` |
| History | Every lifecycle action in `RequestHistory`, readable at `GET /api/requests/{id}/history` |
| `RowVersion` | SQL Server concurrency token (mandatory, [ADR-004](adr/ADR-004-optimistic-concurrency.md)); exposed as the `ETag` |

The current starter has a `BusinessRequest` entity and `RequestStatus` enum; the table above describes a fuller proposed model, and not all fields exist in the starter yet.

### Lifecycle

```text
Draft ──Submit──> PendingApproval
                       │
                ┌──────┴──────┐
                │             │
             Approve        Reject
                │             │
                v             v
            Approved       Rejected
```

Rules:
- New requests start as `Draft`.
- Only drafts can be edited or submitted.
- Only pending requests can be approved or rejected.
- Approved and rejected requests are terminal in the first version.
- Enforce transitions in domain/application logic, not only in the UI.
- Record actor and timestamp for decisions.
- **Approvals follow the organisation hierarchy** (scope change 2026-10-19, [ADR-009](adr/ADR-009-organization-model.md)): departments form a tree, positions report to positions, and people hold positions through assignments (one login, possibly several assignments, one primary). For now a request is approved **one level up** from the position it was raised under; a vacant position is skipped; nobody may approve their own request.
- **Accounts** ([ADR-011](adr/ADR-011-keycloak-for-development.md), scope change 2026-10-20): people **register themselves** through the identity provider (Keycloak), verify their email, and can reset a forgotten password by email; ForgeSuite never stores passwords. A new account can't do anything until an **Admin approves** it and assigns a position. An authenticator app is available as a second factor. **SMS is out of scope**; notification emails are future scope.
- **Configurable approval flows** ([ADR-010](adr/ADR-010-configurable-approval-flows.md), Slice B2): admins define flows (ordered steps: N levels up, the nearest position of a minimum rank, or a fixed position) and rules that choose a flow by department (including sub-departments), request type, amount band and priority. The first matching rule wins; no match uses the default flow (one level up). Flows are versioned and a submitted request keeps the steps it was given.
- Future features may include delegation, resubmission, cancellation, and re-routing when an approver's position becomes vacant.

### API endpoints

| Method | Route | Purpose | Status |
|---|---|---|---|
| POST | `/api/requests` | Create draft request | In starter |
| GET | `/api/requests/{id}` | Get request | In starter |
| GET | `/api/requests?page=1&pageSize=10` | Paginated list | In starter |
| PUT | `/api/requests/{id}` | Update a draft (creator only) | Done (Phase 1, B1) |
| POST | `/api/requests/{id}/submit` | Submit for approval; routed one level up the hierarchy | Done (Phase 1, B1) |
| POST | `/api/requests/{id}/approve` | Approve the current step (holder of its position, not the creator) | Done (Phase 1, B1) |
| POST | `/api/requests/{id}/reject` | Reject pending request; `comment` required | Done (Phase 1, B1; comment D) |
| GET | `/api/requests/{id}/history` | The request's timeline | Done (Phase 1, D) |
| GET | `/api/requests/awaiting-my-approval` | Requests waiting for a position you hold | Done (Phase 1, B1) |
| GET/POST/PUT | `/api/approval-flows`, `/api/approval-flows/{key}` | Configurable approval flows (Admin to change), versioned | Done (Phase 1, B2) |
| GET/POST/PUT | `/api/approval-flow-rules` | Rules choosing a flow by department, type, amount, priority | Done (Phase 1, B2) |

### FlowForge milestones

1. Verify restore, build, and existing tests.
2. Create/apply the initial EF Core migration.
3. Test create, get-by-ID, and paginated list endpoints.
4. Add update-draft behavior.
5. Add submit, approve, and reject use cases/endpoints.
6. Replace the temporary development actor ID with authenticated identity.
7. Add authorization policies for creators and approvers.
8. ~~Add workflow history/audit records.~~ Done (Phase 1, Slice D): `RequestHistory`, decision comments.
9. Add integration tests for HTTP status codes, persistence, and invalid transitions.
10. Document sample requests and responses.

### Acceptance criteria

- Invalid transitions are rejected even when the UI is bypassed.
- Missing IDs return `404 Not Found`.
- Invalid payloads return consistent validation responses.
- Pagination validates page and page size and caps page size.
- Read-only queries avoid unnecessary EF tracking.
- Unit tests cover the state machine.
- Integration tests verify API and database behavior.

## 5. StockPilot — Inventory and Order Service

### Purpose

Manage products, warehouses, stock balances, reservations, and movements with consistent stock accounting.

### Proposed entities

- **Product:** SKU/code, name, description, unit of measure, active flag.
- **Warehouse:** Code, name, location/description, active flag.
- **InventoryBalance:** Product, warehouse, quantity on hand, quantity reserved, concurrency token.
- **StockMovement:** Product, warehouse, movement type, quantity, reference, actor, timestamp.
- **StockReservation:** Order/reference, product, warehouse, quantity, status, optional expiry.
- **Order / OrderLine:** Optional small order model if needed for an end-to-end demo.

### Features

- Create/search products and warehouses.
- Receive and issue stock.
- Transfer stock between warehouses.
- Reserve stock for an order/request.
- Release or consume reservations.
- Query current balances and movement history.
- Report low stock.

### Business rules

- Movement quantities must be positive.
- A stock issue cannot exceed available quantity.
- Available quantity is generally `QuantityOnHand - QuantityReserved`.
- Reservation and balance changes must be atomic.
- Each balance-changing action creates a movement record.
- A transfer decreases source and increases destination stock in one transaction.
- Use idempotency for critical commands to avoid duplicate movements from retries.
- Use row-version concurrency or guarded transactional updates to prevent overselling.

### Example endpoints

| Method | Route |
|---|---|
| POST | `/api/products` |
| GET | `/api/products` |
| POST | `/api/warehouses` |
| GET | `/api/inventory/balances` |
| POST | `/api/inventory/receipts` |
| POST | `/api/inventory/issues` |
| POST | `/api/inventory/transfers` |
| POST | `/api/inventory/reservations` |
| POST | `/api/inventory/reservations/{id}/release` |
| GET | `/api/inventory/movements` |

### Integrations

FlowForge may reference a stock-related request, but StockPilot remains authoritative for stock. IncidentHub may record operational failures but must not alter inventory. DevGate controls external access to selected APIs.

### Acceptance criteria

- Concurrent requests cannot reserve more stock than is available.
- Every adjustment has an auditable movement record.
- Transfers are all-or-nothing.
- Insufficient stock and invalid quantities return meaningful errors.
- Unit tests cover rules; integration tests cover transactions and concurrency.

## 6. IncidentHub — Incident and SLA Service

### Purpose

Track operational issues from creation through resolution, assign responsibility, measure SLA targets, and record escalations.

### Proposed entities

- **Incident:** Title, description, category, priority, status, creator, assignee, timestamps.
- **SlaPolicy:** Priority/category, response target, resolution target, enabled flag.
- **IncidentAssignmentHistory:** Previous/new assignee, actor, timestamp.
- **IncidentStatusHistory:** Old/new status, actor, timestamp.
- **EscalationRecord:** Breached target, escalation stage, action, timestamp.

### Suggested lifecycle

```text
New -> Assigned -> InProgress -> Resolved -> Closed
          │             │
          └─────────────┴──> Escalation may be recorded
```

Treat escalation as a recorded action/condition rather than necessarily a permanent status. Define and test all permitted transitions.

### Features

- Create incidents with priority/category.
- Assign and reassign incidents.
- Track status and comments.
- Calculate response/resolution deadlines from SLA policies.
- Find incidents approaching or exceeding SLA targets.
- Record escalation actions.
- Filter by status, priority, assignee, and overdue state.
- Maintain an auditable timeline.

### Background processing

A hosted background service can periodically identify incidents nearing or exceeding deadlines. It should:
- Use a configurable interval.
- Avoid duplicate escalations on repeated checks.
- Persist escalation records.
- Log failures and allow safe retries.

Add a durable job scheduler or queue only if the requirements justify it.

### Example endpoints

| Method | Route |
|---|---|
| POST | `/api/incidents` |
| GET | `/api/incidents` |
| GET | `/api/incidents/{id}` |
| POST | `/api/incidents/{id}/assign` |
| POST | `/api/incidents/{id}/status` |
| GET | `/api/incidents/{id}/history` |
| GET | `/api/incidents/sla/overdue` |
| POST | `/api/incidents/{id}/escalate` |

### Acceptance criteria

- SLA calculations use UTC timestamps and documented policies.
- Repeated background checks do not duplicate escalations.
- Status and assignment changes are auditable.
- Overdue queries and background logic are tested.

## 7. DevGate — API Key and Usage Service

### Purpose

Manage credentials and usage policies for external applications consuming ForgeSuite APIs. **DevGate is not the internal identity provider.** Human sign-in should use a separate or standard authentication setup.

### Proposed entities

- **ApiClient:** Registered external application and owner.
- **ApiCredential:** Key identifier, secure hash/verifier, created/expiry/revocation timestamps.
- **ApiScope:** Permission granted to a client.
- **ApiSubscription:** Plan or usage policy.
- **ApiUsageRecord:** Client, route/category, timestamp, status code, duration, usage units.
- **RateLimitPolicy:** Allowed request volume and time window.
- **AuditRecord:** Administrative credential/policy actions.

### Features

- Register external clients.
- Generate API keys and show them only once.
- Store a suitable hash/verifier, not recoverable plaintext keys.
- Revoke and rotate keys.
- Assign scopes and subscriptions.
- Enforce rate limits.
- Record usage and provide usage reports.
- Audit administrative actions.

### Security requirements

- Never commit real keys/secrets.
- Never log full API keys.
- Generate keys cryptographically securely.
- Validate credentials without storing plaintext.
- Enforce scopes at the API boundary.
- Use HTTPS outside local development.
- Check expiry and revocation.
- Return `429 Too Many Requests` when appropriate.
- Do not store sensitive payloads in usage telemetry.

### Example endpoints

| Method | Route |
|---|---|
| POST | `/api/clients` |
| GET | `/api/clients` |
| POST | `/api/clients/{id}/keys` |
| POST | `/api/clients/{id}/keys/{keyId}/revoke` |
| POST | `/api/clients/{id}/keys/{keyId}/rotate` |
| PUT | `/api/clients/{id}/scopes` |
| GET | `/api/usage` |
| GET | `/api/clients/{id}/usage` |

### Acceptance criteria

- A newly issued key is shown only once.
- Expired/revoked keys are rejected.
- Missing scopes cause access denial.
- Rate limits are consistently enforced.
- Usage records never contain plaintext credentials.
- Tests cover key lifecycle, scopes, and rate limiting.

## 8. Frontend — ForgeSuite Web

### Navigation

- Dashboard
- Requests / Approvals
- Inventory
- Incidents
- API Clients / Usage
- Administration

### Screens

**Dashboard:** Pending approvals, inventory alerts, open/overdue incidents, API usage summary.

**Requests:** Paginated list, create/edit, details/timeline, submit/approve/reject actions based on permissions.

**Inventory:** Products, warehouses, balances, receive/issue/transfer/reserve actions, movement history.

**Incidents:** Filterable list, details, assignment, status, SLA indicators, history, escalation timeline.

**API Clients:** Client registration, key lifecycle, scopes, usage summaries, rate-limit status.

### Frontend conventions

- Define TypeScript types for API contracts.
- Keep HTTP calls in a dedicated API/service layer.
- Handle loading, empty, success, and error states.
- Do not rely on frontend-only business rules.
- Separate shared UI components from module-specific features.
- Provide responsive layout and basic accessibility.
- Add frontend tests after core backend rules and integration tests are covered.

## 9. API Design Standards

- Use resource-oriented routes and appropriate HTTP methods.
- Return consistent problem details for errors.
- Validate inputs at the API boundary and enforce invariants in domain/application logic.
- Use pagination for collection endpoints.
- Define filtering and sorting parameters explicitly.
- Use UTC timestamps.
- Return DTOs rather than EF Core entities.
- Document endpoints with OpenAPI.
- Add correlation/request IDs to logs.
- Do not return stack traces or internal exception details in production.

| Status | Meaning |
|---|---|
| `200 OK` | Successful read/action with response |
| `201 Created` | Resource created |
| `204 No Content` | Successful operation with no body |
| `400 Bad Request` | Invalid request/validation |
| `401 Unauthorized` | Missing/invalid authentication |
| `403 Forbidden` | Caller lacks permission |
| `404 Not Found` | Resource missing/not visible |
| `409 Conflict` | State/concurrency conflict |
| `429 Too Many Requests` | Rate limit exceeded |
| `500 Internal Server Error` | Unexpected failure |

## 10. Data and Persistence Strategy

- Use SQL Server and EF Core migrations.
- Group each module's tables and configuration clearly.
- Keep data ownership within the owning module.
- Add indexes for frequently queried columns.
- Use transactions for atomic operations.
- Use concurrency control for contested stock and request updates.
- Avoid unbounded queries.
- Use deterministic development seed data.
- Use `AsNoTracking()` for read-only EF Core queries where appropriate.
- Do not store secrets in plaintext.

## 11. Testing Strategy

### Unit tests

Examples:
- FlowForge cannot approve a draft or edit a submitted request.
- StockPilot cannot reserve more than available stock.
- Stock transfers preserve total quantity.
- IncidentHub calculates SLA deadlines correctly.
- DevGate rejects revoked credentials and missing scopes.

### Integration tests

Examples:
- Create and retrieve a request through HTTP.
- Invalid transitions return a conflict response.
- Stock transfers are all-or-nothing.
- Concurrent reservations cannot oversell.
- Escalation is idempotent.
- Rate limits return `429`.

Test business behavior, not implementation details. Tests should be independent and repeatable. Do not use an in-memory database as proof of SQL Server transaction or concurrency behavior; use a compatible relational test strategy for those concerns.

## 12. Security and Observability

### Security
- Implement authentication before exposing sensitive operations.
- Enforce authorization on the server.
- Use policies for approval/admin operations.
- Validate all inputs.
- Keep secrets in environment variables or a secret store.
- Restrict CORS to known frontend origins.
- Use HTTPS outside local development.
- Apply rate limits to externally exposed endpoints.
- Avoid logging secrets and sensitive payloads.

### Observability
- Use structured logs and correlation IDs.
- Log important state changes and operational failures.
- Add health endpoints.
- Add metrics and distributed tracing as integrations grow.
- Keep sensitive data out of logs.

## 13. Docker and CI/CD

### Local environment
Eventually containerize:
- Backend API.
- React frontend.
- SQL Server container or documented external development database.
- Gateway/reverse proxy.

Use Docker Compose for repeatable startup and document data reset procedures.

### GitHub Actions pipeline
1. Checkout code.
2. Install the correct .NET SDK and Node.js version.
3. Restore .NET packages.
4. Build the solution.
5. Run unit/integration tests.
6. Install frontend dependencies.
7. Run frontend lint/tests/build.
8. Build container images.
9. Publish artifacts/images only after required checks pass.

Cloud deployment is a later milestone. Do not claim production readiness until secrets, configuration, health checks, logs, database migrations, and rollback behavior are addressed.

## 14. Integration Strategy

### First pass
- One UI navigates across all four modules.
- FlowForge may store a reference to a related business entity but does not own that entity's data.
- StockPilot remains authoritative for stock.
- IncidentHub records operational incidents.
- DevGate protects selected external API routes.

Start with explicit synchronous HTTP or in-process application contracts. Add asynchronous messaging when a concrete reliability or decoupling requirement exists.

### Candidate future events
- `RequestSubmitted`
- `RequestApproved`
- `StockReservationCreated`
- `StockReservationFailed`
- `IncidentCreated`
- `IncidentEscalated`
- `ApiCredentialRevoked`

These are proposed names, not implemented contracts. Define versioned schemas, producer/consumer ownership, idempotency, and retry/failure handling before adopting them.

### Distributed-system topics
- Timeouts and partial failures.
- Safe retries and idempotency.
- Eventual consistency.
- Outbox/inbox patterns when justified.
- Correlation IDs and distributed tracing.
- Contract versioning and backward compatibility.
- Service-specific health and deployment.
- Cross-service query design.

## 15. Four-Week Roadmap

### Week 1 — FlowForge
- Run and verify the starter.
- Create/apply the EF Core migration.
- Complete CRUD and workflow transitions.
- Add authentication/authorization foundations and workflow history.
- Add tests, API examples, and setup documentation.

**Deliverable:** Working workflow API with database migrations and automated tests.

### Week 2 — StockPilot
- Product and warehouse management.
- Inventory balances and movement records.
- Receive, issue, transfer, and reservation flows.
- Transactions and concurrency control.
- Tests for stock invariants.

**Deliverable:** Inventory API that demonstrates prevention of overselling and auditable movements.

### Week 3 — IncidentHub + DevGate
- Incident lifecycle, assignment, SLA policy, overdue detection.
- Idempotent escalation handling.
- External client registration and key lifecycle.
- Scopes, rate limiting, usage tracking.
- Security-focused tests.

**Deliverable:** Incident/SLA and API-access APIs.

### Week 4 — Frontend, integration, delivery
- React + TypeScript interface.
- Gateway/reverse proxy.
- Docker Compose.
- GitHub Actions CI.
- Architecture diagrams and documentation.
- Demo data, screenshots, and end-to-end demonstration.

**Deliverable:** Reproducible integrated portfolio application.

This is an intensive target; debugging and production-grade hardening may extend the timeline.

## 16. Definition of Done

For each meaningful feature:
- [ ] Business rule is documented.
- [ ] Domain/application logic enforces it.
- [ ] Request validation exists.
- [ ] HTTP status codes/error responses are appropriate.
- [ ] Persistence and transaction behavior are correct.
- [ ] Unit tests cover important rules.
- [ ] Integration tests cover important API/database paths.
- [ ] Authorization is enforced where needed.
- [ ] Logs are useful and contain no secrets.
- [ ] API docs and README are updated.
- [ ] Build and tests pass.

## 17. GitHub Repository and Resume Presentation

### Repository
Suggested name: `ForgeSuite`

### Description
> Enterprise operations platform built with ASP.NET Core 10, EF Core, SQL Server, React, and TypeScript. Includes workflow approvals, inventory management, incident/SLA tracking, and external API access management, with a modular-monolith foundation and an evolution path to microservices.

### Repository contents
- Root README and setup guide.
- Architecture diagram.
- Module-specific documentation.
- OpenAPI documentation/examples.
- Migration instructions.
- Docker Compose setup.
- GitHub Actions workflow.
- Unit and integration tests.
- Screenshots/demo recording once the frontend exists.
- Architecture Decision Records (ADRs).

### Useful ADR topics
1. Why start as a modular monolith?
2. How are module boundaries enforced?
3. How is inventory concurrency handled?
4. How are API keys stored and validated?
5. Why use synchronous HTTP first?
6. When should a module become a microservice?

### Resume bullet — use only after implementation
> Developed ForgeSuite, a modular enterprise operations platform using ASP.NET Core, EF Core, SQL Server, React, and TypeScript. Implemented workflow approvals, inventory reservations, incident/SLA tracking, and API-client access management, with automated testing and containerized delivery.

Only claim features, deployment, or outcomes that you have implemented and can confidently explain.

## 18. Current Starter Project Status

The initial downloadable artifact is **ForgeSuite Week 1 — FlowForge Starter**.

It contains:
- `ForgeSuite.sln`
- `src/FlowForge.Api/FlowForge.Api.csproj`
- ASP.NET Core 10 API setup.
- SQL Server LocalDB development connection string.
- `BusinessRequest` entity.
- `RequestStatus` enum: `Draft`, `PendingApproval`, `Approved`, `Rejected`.
- `FlowForgeDbContext` with EF Core mapping and indexes.
- Request creation, retrieval by ID, and paginated listing endpoints.
- Create/response DTOs.
- Development-only actor ID placeholder.
- xUnit domain tests covering five basic state/editing rules.
- `.gitignore`, `.env.example`, and README.

### Not yet complete or verified
- The starter has not been verified by running a build in the user's local .NET/SQL Server environment.
- The initial migration has not yet been generated.
- Update, submit, approve, and reject HTTP endpoints are planned.
- Authentication and authorization are incomplete.
- The development actor ID placeholder must be removed.
- Audit history, integration tests, frontend, gateway, Docker, and CI are future milestones.

### Initial setup commands

Run from the repository root after confirming that the .NET 10 SDK is installed:

```bash
dotnet --info
dotnet restore ForgeSuite.sln
dotnet build ForgeSuite.sln
dotnet tool install --global dotnet-ef
dotnet ef migrations add InitialCreate --project src/FlowForge.Api --startup-project src/FlowForge.Api
dotnet ef database update --project src/FlowForge.Api --startup-project src/FlowForge.Api
dotnet run --project src/FlowForge.Api
dotnet test ForgeSuite.sln
```

If `dotnet-ef` is already installed, update it as needed instead of installing it again. The LocalDB connection string assumes Windows with SQL Server LocalDB installed. Capture full error messages and fix build/test issues before adding features.

## 19. Immediate Next Actions

1. Download and extract the FlowForge starter.
2. Confirm the installed SDK with `dotnet --info`.
3. Restore, build, and run the existing tests.
4. Fix any compile/package issues before adding functionality.
5. Create and apply the initial migration.
6. Run the API and test create/get/list.
7. Add update and lifecycle endpoints.
8. Add authentication/authorization and remove the development actor placeholder.
9. Add workflow history and integration tests.
10. Start StockPilot only after FlowForge is stable.

### First milestone checklist
- [ ] Solution restores.
- [ ] Solution builds.
- [ ] Existing tests pass.
- [ ] Migration is created and applied.
- [ ] API starts locally.
- [ ] A request can be created.
- [ ] The request can be retrieved by ID.
- [ ] Paginated listing works.
- [ ] Invalid state transitions are rejected after lifecycle endpoints are implemented.

## 20. Guiding Principles

1. Understand code rather than copy it; be able to explain every important class and decision.
2. Build one working vertical slice before expanding scope.
3. Enforce business rules server-side.
4. Keep module ownership explicit and avoid direct cross-module table writes.
5. Test invariants, especially workflow transitions, stock quantities, SLA escalation, and credential validation.
6. Introduce microservices only when boundaries and requirements justify them.
7. Document trade-offs and alternatives.
8. Distinguish implemented functionality from planned architecture.

**Success means a coherent, demonstrable application with correct business behavior, clear module boundaries, automated tests, reproducible setup, and architecture that you can confidently explain in an interview.**
