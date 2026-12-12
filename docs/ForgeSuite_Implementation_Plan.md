# ForgeSuite — Implementation Plan & Flow Diagrams

This plan ties together the scope document and the gaps found in the requirements analysis.
Each gap is resolved in a specific phase, and each phase ends with a quality gate based on the Definition of Done.

> Timeline: about 8 weeks for one developer, instead of the original 4. Start date assumed: Mon 19 Oct 2026.

---

## 1. Master Flow — Requirements → Decisions → Phases → Deliverables

```mermaid
flowchart TD
    REQ["ForgeSuite Scope Document"] --> GAPS["Requirements Analysis<br/>gaps, risks, MoSCoW"]
    GAPS --> P0

    subgraph P0["Phase 0 · Foundations · Days 1-3"]
        A0["Verify starter<br/>restore, build, run 5 tests"] --> A1["ADR-001 Identity and roles<br/>JWT, Requester / Approver / Admin …<br/>no self-approval"]
        A0 --> A2["ADR-002 Module layout<br/>folders per module + architecture tests"]
        A0 --> A3["ADR-003 DbContext and SQL schema per module<br/>own migrations history table"]
        A0 --> A4["ADR-007 Integration tests<br/>Testcontainers SQL Server"]
        A1 & A2 & A3 & A4 --> A5["BuildingBlocks<br/>ProblemDetails, PagedResult, max pageSize 100<br/>TimeProvider, correlation IDs, health checks"]
        A5 --> A6["CI skeleton<br/>GitHub Actions build + test"]
    end

    A6 --> G0{"Gate 0<br/>builds, tests green,<br/>ADRs written?"}
    G0 -- No --> A0
    G0 -- Yes --> P1

    subgraph P1["Phase 1 · FlowForge · Weeks 1-2"]
        F1["Refactor starter into Modules/FlowForge<br/>InitialCreate migration in flowforge schema"] --> F2["Mandatory RowVersion<br/>If-Match / 409 on conflict"]
        F2 --> F3["PUT update draft"]
        F3 --> F4["Submit / Approve / Reject<br/>domain state machine"]
        F4 --> F5["Auth policies<br/>remove dev actor placeholder"]
        F5 --> FO["Org structure ADR-009<br/>departments, positions, assignments"]
        FO --> FA["Approval engine<br/>configurable flows and rules, ADR-010"]
        FA --> F6
        F6["RequestHistory audit records<br/>(done, Slice D: Phase 1 complete)"]
        F6 --> F7["Integration tests<br/>201, 404, 400, 409, 403"]
        F7 --> F8["OpenAPI examples + README"]
    end

    F8 --> G1{"Gate 1<br/>FlowForge DoD met?"}
    G1 -- No --> F1
    G1 -- Yes --> P2

    subgraph P2["Phase 2 · StockPilot · Weeks 3-4"]
        S1["Product and Warehouse<br/>active flag, reorder threshold"] --> S2["InventoryBalance + RowVersion<br/>StockMovement ledger"]
        S2 --> S3["Receipts, Issues, Adjustments"]
        S3 --> S4["Transfers<br/>single transaction, source != destination"]
        S4 --> S5["Reservations<br/>reserve, release, consume, expiry job"]
        S5 --> S6["ADR-005 Idempotency-Key<br/>store + replay response"]
        S6 --> S7["ADR-004 Concurrency<br/>parallel oversell test on real SQL Server"]
        S7 --> S8["Low-stock report + movement history"]
    end

    S8 --> G2{"Gate 2<br/>no oversell proven,<br/>every change audited?"}
    G2 -- No --> S2
    G2 -- Yes --> P3 & P4

    subgraph P3["Phase 3 · IncidentHub · Week 5"]
        I1["Define full transition table<br/>incl. reopen decision"] --> I2["SlaPolicy + deadline calculation<br/>24/7, UTC, TimeProvider"]
        I2 --> I3["Assign, status, history endpoints"]
        I3 --> I4["Overdue and approaching queries"]
        I4 --> I5["Background escalation service<br/>unique index IncidentId + Target + Stage"]
        I5 --> I6["Tests: SLA math, idempotent escalation"]
    end

    subgraph P4["Phase 4 · DevGate · Weeks 5-6"]
        D1["ADR-006 Key format<br/>prefix_keyId_secret, HMAC-SHA256 + pepper"] --> D2["Clients + issue key shown once"]
        D2 --> D3["Revoke, rotate with grace period"]
        D3 --> D4["Scope catalog<br/>ApiKey auth scheme beside JWT"]
        D4 --> D5["Rate limiting per client, 429<br/>single-instance, documented"]
        D5 --> D6["Buffered usage recording<br/>no secrets, retention policy"]
        D6 --> D7["Security tests<br/>revoked, expired, missing scope, 429"]
    end

    I6 --> G3{"Gate 3<br/>all four modules meet DoD?"}
    D7 --> G3
    G3 -- No --> P3
    G3 -- Yes --> P5

    subgraph P5["Phase 5 · Integration · Week 6"]
        X1["ADR-008 End-to-end scenario<br/>approved stock request triggers reservation"] --> X2["In-process application contracts<br/>no cross-module table writes"]
        X2 --> X3["Failure path<br/>reservation failed opens incident"]
        X3 --> X4["DevGate protects external StockPilot routes"]
        X4 --> X5["Outbox only if failure handling needs it"]
    end

    X5 --> P6

    subgraph P6["Phase 6 · Frontend · Week 7"]
        W1["Vite + React + TypeScript"] --> W2["Types generated from OpenAPI<br/>TanStack Query service layer"]
        W2 --> W3["Auth flow + role-aware actions"]
        W3 --> W4["Requests → Inventory → Incidents → API Clients → Dashboard"]
        W4 --> W5["Loading, empty, error states<br/>responsive + accessibility basics"]
    end

    W5 --> P7

    subgraph P7["Phase 7 · Delivery · Week 8"]
        R1["Docker Compose<br/>api, web, sqlserver"] --> R2["YARP gateway<br/>optional, documented purpose"]
        R2 --> R3["Full CI pipeline<br/>dotnet + node + images"]
        R3 --> R4["Architecture diagram, ADRs, seed data"]
        R4 --> R5["Screenshots + demo recording"]
    end

    R5 --> DONE(["Portfolio-ready ForgeSuite"])
```

---

## 2. Target Architecture — How the modules connect

```mermaid
flowchart LR
    USER["Browser<br/>React + TypeScript"] --> GW
    EXT["External API client"] -->|"X-Api-Key"| GW
    GW["YARP Gateway<br/>optional until extraction"] --> HOST

    subgraph HOST["ForgeSuite.Api · composition root"]
        direction TB
        MW["Middleware<br/>correlation ID, ProblemDetails,<br/>JWT auth, ApiKey auth, rate limiter"]
        MW --> FF["FlowForge<br/>requests, approvals, history"]
        MW --> SP["StockPilot<br/>stock, reservations, movements"]
        MW --> IH["IncidentHub<br/>incidents, SLA, escalations"]
        MW --> DG["DevGate<br/>clients, keys, scopes, usage"]
        BB["BuildingBlocks<br/>small shared utilities"]
        BG["Hosted services<br/>SLA checker, reservation expiry,<br/>usage flusher"]
    end

    FF -->|"ReserveStock contract"| SP
    SP -->|"ReservationFailed → open incident"| IH
    DG -.->|"validates key, scope, quota"| MW
    BG -.-> IH
    BG -.-> SP
    BG -.-> DG

    subgraph DB["SQL Server · one database, separate schemas"]
        S1[("flowforge")]
        S2[("stockpilot")]
        S3[("incidenthub")]
        S4[("devgate")]
    end

    FF --> S1
    SP --> S2
    IH --> S3
    DG --> S4
```

Rule: each module reads and writes **only its own schema**. Modules talk to each other only through application contracts.

---

## 3. FlowForge — Request Lifecycle

```mermaid
stateDiagram-v2
    [*] --> Draft : POST /api/requests
    Draft --> Draft : PUT update, creator only
    Draft --> PendingApproval : POST submit, creator only
    PendingApproval --> Approved : POST approve, Approver and not creator
    PendingApproval --> Rejected : POST reject, Approver, comment required
    Approved --> [*]
    Rejected --> [*]

    note right of PendingApproval
        Any other transition returns 409 Conflict.
        A stale If-Match returns 412; a race at save returns 409 (ADR-004).
        Every transition writes a RequestHistory row.
    end note
```

---

## 4. IncidentHub — Proposed Lifecycle

```mermaid
stateDiagram-v2
    [*] --> New : POST /api/incidents
    New --> Assigned : assign
    Assigned --> Assigned : reassign
    Assigned --> InProgress : start work
    InProgress --> Assigned : reassign
    InProgress --> Resolved : resolve
    Resolved --> InProgress : reopen, decision for ADR
    Resolved --> Closed : close
    Closed --> [*]

    note left of InProgress
        Escalation is a record, not a status.
        The background SLA checker inserts an EscalationRecord.
        A unique index makes repeated checks idempotent.
    end note
```

---

## 5. StockPilot — Reservation with Idempotency and Concurrency

```mermaid
sequenceDiagram
    autonumber
    participant C as Client
    participant API as StockPilot API
    participant IDEM as Idempotency store
    participant DB as SQL Server stockpilot

    C->>API: POST /api/inventory/reservations with Idempotency-Key
    API->>IDEM: Look up key
    alt Key seen before with same payload
        IDEM-->>API: Stored response
        API-->>C: Replay original response
    else Key seen before with different payload
        API-->>C: 422 Unprocessable Entity
    else New key
        API->>DB: Begin transaction
        API->>DB: Load InventoryBalance with RowVersion
        alt Available stock is less than quantity
            API->>DB: Rollback
            API-->>C: 409 Insufficient stock
        else Enough stock
            API->>DB: QuantityReserved += qty, insert Reservation and StockMovement
            alt RowVersion changed by a concurrent request
                DB-->>API: DbUpdateConcurrencyException
                API->>DB: Rollback, retry once or return 409
            else Saved
                API->>IDEM: Store key and response
                API->>DB: Commit
                API-->>C: 201 Created
            end
        end
    end
```

---

## 6. Cross-Module Scenario — Phase 5

```mermaid
sequenceDiagram
    autonumber
    actor Approver
    participant FF as FlowForge
    participant SP as StockPilot
    participant IH as IncidentHub

    Approver->>FF: POST /api/requests/id/approve
    FF->>FF: Validate transition and approver is not creator
    FF->>SP: ReserveStock contract with requestId as idempotency key
    alt Reservation succeeds
        SP-->>FF: ReservationId
        FF->>FF: Status Approved, store ReservationId reference
        FF-->>Approver: 200 OK
    else Insufficient stock or failure
        SP-->>FF: ReservationFailed
        FF->>IH: CreateIncident contract, category Inventory
        FF-->>Approver: 409 with problem details, request stays Pending
    end
```

**As built (2026-11-11, [ADR-008](adr/ADR-008-cross-module-approval-reservation.md)): Phase 5 complete.**

| Plan step | Delivered |
|---|---|
| X1 End-to-end scenario | P5-1 request lines (`IInventoryCatalog`), P5-2 the final approval reserves every line all or nothing (`IStockReservations`), P5-3 a shortage becomes one incident per request (`IIncidentReporter`); `CrossModule/StockRequestStoryTests`, `ForgeSuite.Api.http` steps 90–99 |
| X2 In-process contracts, no cross-module table writes | Three contracts in `ForgeSuite.Contracts`, each implemented by the module that owns the data; results instead of exceptions |
| X3 Failure path opens an incident | P5-3: best effort (a failure is logged; the approver still gets the 409); repeats while open become comments |
| X4 DevGate protects external StockPilot routes | Done in P4-2 (`/external/v1/stock/balances`, scope `stock.read`) |
| X5 Outbox only if failure handling needs it | Not needed: reserve-then-save, idempotent per source, plus an update lock per decision (ADR-008 amendment) keep the modules consistent |

The diagram's two differences from the build: reserving happens only at the **final** approval, and decisions on one request are serialised first.

---

## 7. Timeline

```mermaid
gantt
    title ForgeSuite Implementation Timeline
    dateFormat YYYY-MM-DD
    axisFormat %d %b
    excludes weekends

    section Phase 0 Foundations
    Verify starter and ADRs 1 2 3 7       :p0a, 2026-10-19, 2d
    BuildingBlocks and CI skeleton        :p0b, after p0a, 1d

    section Phase 1 FlowForge
    Refactor and migration                :p1a, after p0b, 2d
    Update and lifecycle endpoints        :p1b, after p1a, 3d
    Auth policies and history             :p1c, after p1b, 2d
    Integration tests and docs            :p1d, after p1c, 2d
    Gate 1                                :milestone, g1, after p1d, 0d

    section Phase 2 StockPilot
    Catalog and balances                  :p2a, after g1, 2d
    Receipts issues adjustments transfers :p2b, after p2a, 3d
    Reservations and idempotency          :p2c, after p2b, 3d
    Concurrency tests and reports         :p2d, after p2c, 2d
    Gate 2                                :milestone, g2, after p2d, 0d

    section Phase 3 IncidentHub
    Lifecycle and SLA                     :p3a, after g2, 3d
    Escalation service and tests          :p3b, after p3a, 2d

    section Phase 4 DevGate
    Keys and scopes                       :p4a, after g2, 4d
    Rate limits usage and security tests  :p4b, after p4a, 3d
    Gate 3                                :milestone, g3, after p4b, 0d

    section Phase 5 Integration
    Cross-module scenario                 :p5, after g3, 3d

    section Phase 6 Frontend
    React app and screens                 :p6, after p5, 5d

    section Phase 7 Delivery
    Docker CI docs demo                   :p7, after p6, 5d
```

> **Order change (2026-10-20, ISSUE-025):** after Phase 1, a **UI phase (U1–U5)** runs before Phase 2: Keycloak + Mailpit for development (ADR-011), account approval, request visibility (ISSUE-013), the React shell (Home, sign-in, logout, dashboard) and an admin registrations screen. The rest of Phase 6 (module screens) follows each module as it is built; Phase 7 keeps production hosting, the gateway and the demo.

> Phases 3 and 4 overlap on the chart. As a solo developer, either work on them alternately or run them back to back. Running them back to back adds about 1 week.

---

## 8. Where Each Analysis Gap Is Resolved

| Gap from the analysis | Resolved in | Artifact |
|---|---|---|
| No identity provider or roles model | Phase 0 | ADR-001 |
| Self-approval rule not stated | Phase 0 → 1 | ADR-001, FlowForge domain (per person, ADR-009) |
| Department hierarchy and multi-step approvals (scope change 2026-10-19) | Phase 1 | ADR-009, ADR-010; about +2 weeks |
| Starter vs. target project structure | Phase 0 → 1 | ADR-002, refactor step F1 |
| DbContext / migrations strategy | Phase 0 | ADR-003 |
| LocalDB vs. CI / Docker | Phase 0 | ADR-007, Testcontainers |
| Pagination envelope and cap | Phase 0 | BuildingBlocks `PagedResult` |
| RowVersion "optional" contradicts §10 | Phase 1 | Mandatory RowVersion, ADR-004 (done in Slice C) |
| Missing consume endpoint, adjustments, reorder threshold | Phase 2 | S1, S3, S5 |
| Reservation expiry has no owner | Phase 2 | Expiry hosted service |
| Idempotency mechanism undefined | Phase 2 | ADR-005 |
| Incident transitions and SLA semantics incomplete | Phase 3 | Transition table, I1-I2 |
| Duplicate escalations across instances | Phase 3 | Unique DB index |
| API key format and hashing | Phase 4 | ADR-006 |
| Rate limiter is per-instance | Phase 4 | Documented limitation, Redis later (ADR-018, P4-2) |
| Usage recording must not slow requests; retention | Phase 4 | Buffered writer, 90-day purge (ADR-018 §Usage, P4-3) |
| No concrete integration scenario | Phase 5 | ADR-008, scenario in section 6 |
| Gateway adds little to a monolith | Phase 7 | Optional, documented purpose |
| Frontend stack unspecified | UI phase (U4), pulled forward | Vite, React + TS, MUI core, TanStack Query, React Hook Form + Zod, OpenAPI types (all free/open source) |
| No login, registration or password reset for humans | UI phase (U1) | ADR-011: Keycloak (dev), Mailpit, self-registration with approval |
| Escalations are recorded but nobody is notified; no notifications at all | Phase 8 (P8-2…P8-5) | Notifications module, outbox, ADR-023 (planned); see §10 |
| A request can't be cancelled, withdrawn or resubmitted | Phase 8 (P8-6) | Request lifecycle extension |
| No metrics or tracing (scope §12) | Phase 8 (P8-7) | OpenTelemetry |

---

## 9. Quality Gate Checklist (applies at every gate)

Gate reports: [Gate 2 · StockPilot](gates/Gate-2-StockPilot.md) (2026-11-03), [Gate 3 · All four modules](gates/Gate-3-All-Modules.md) (2026-11-10). Gates 0 and 1 weren't written up as reports; Gate 3 reviews FlowForge (Phase 1) formally.

- [ ] Business rules documented and enforced in domain/application code
- [ ] Validation returns consistent ProblemDetails
- [ ] Status codes are correct: 200 / 201 / 204 / 400 / 401 / 403 / 404 / 409 / 429
- [ ] Transactions and concurrency verified against real SQL Server
- [ ] Unit tests cover the invariants
- [ ] Integration tests cover the API and database paths
- [ ] Authorization enforced on the server
- [ ] Logs are structured and contain no secrets
- [ ] OpenAPI docs and README updated
- [ ] CI is green

---

## 10. Phase 8 — Improvements and notifications to the responsible people

Planned 2026-11-19, after Phase 7 completed every planned phase; updated 2026-12-12 (notifications ADR renumbered to 023, since ADR-022 went to the UI enhancement; quick win A6; order after UI-3/UI-4). Built from a review of the whole project: the scope's "future" items, the gap register, the Phase 7 review's known gaps, and a scan of the code and CI.

### 10.1 What the review found

**Quick wins** (one slice, P8-1):

| # | Change | Why |
|---|---|---|
| A1 | One Node version source: `.nvmrc` (24), `node-version-file` in CI, `engines` `>=24` | Today three places disagree: `engines` `>=22.22.0`, CI `24.x`, web Dockerfile `24.22.1` |
| A2 | Dependabot (npm, NuGet, Actions, Docker), CodeQL, `concurrency` with cancel-in-progress | No automated dependency or code scanning |
| A3 | `errorElement` on the root route, reusing `ErrorPanel` | A render error shows React Router's developer page |
| A4 | A named loading overlay in `PagedGrid` | Every refetch shows an unnamed progressbar inside `role="grid"` (ISSUE-114) |
| A5 | Optional reply delay in the `recording()` test helper, run once in CI | Finds "sent, not answered" races before CI does (ISSUE-114) |
| A6 | Clear the `npm audit` advisories: `react-router` 8.4.0 → 8.5.4, and the eslint toolchain | One high (SSR and turbo-stream paths this SPA doesn't use) and one critical in dev-only tooling (ISSUE-118, found 2026-12-12); A2's Dependabot keeps it clear afterwards |

**Features:** notifications (§10.2); cancel, withdraw and resubmit a request (`RequestStatus` has four states; scope §4 "future features"); re-routing a step whose position fell vacant, and delegation; disabling the Keycloak login on deactivation (ADR-012); enforced monthly quotas; a wider external API (it is read-only today: `whoami`, `usage`, `stock/balances`).

**Observability:** OpenTelemetry traces and metrics (none today; correlation ids and health checks exist) and business metrics.

**Before real data or an internet-facing deployment**, in order (Phase 7 review §4): a BFF with cookie sessions and shared Data Protection keys; a secret store, real certificates, encrypted SQL; production Keycloak; signed images with a vulnerability scan and SBOM; backups and expand/contract migrations; Redis for shared rate limits.

**Later, for learning:** extract one module as a service (scope §3 Stage 2); temporal tables for history. **Code health:** split the largest files when next touched (`apiClients/Tabs.tsx`, `RequestFormPage.tsx`, `RulesTab.tsx`, `IncidentsController.cs`); coverage reports in CI as information.

### 10.2 Notifications: only the people responsible

Decisions (2026-11-19): **in-app and email**, with email switchable off per kind; **management** is the **reporting-line manager**; **warehouses get responsible positions**.

The rule: a notification goes to the people responsible for **that record**, never to a role or to everyone. If A raised order D and B approves it, C hears nothing about it, in the app or by email.

```mermaid
flowchart LR
    CHG[Change in a module<br/>e.g. request submitted] -->|same transaction| OUT[(Outbox row<br/>in the module's schema)]
    OUT --> DSP[Dispatcher job<br/>PeriodicJobs]
    DSP --> RES{Recipient resolver}
    RES -->|users named| U[Creator, reporter,<br/>assignee, owner]
    RES -->|positions named| H[Active holders<br/>GetActiveHoldersAsync]
    RES -->|manager of a position| M[Nearest staffed position above<br/>GetReportingChainAsync]
    U & H & M --> F[Minus the actor,<br/>each person once]
    F --> INB[(In-app notification<br/>per recipient)]
    F --> MAIL[Email queue<br/>unless muted] --> SMTP[SMTP · Mailpit]
```

**Recipient rules**, applied to every event:
1. Users named by the record (creator, reporter, assignee, client owner).
2. Positions named by the record, resolved to their active holders.
3. The manager of a position: the nearest position above it that has holders, one level only, skipping vacant ones (as approval routing does).
4. Never the person who acted.
5. Each person once per event.

A notification is readable only by its recipient; anyone else gets 404 (the ADR-013 pattern).

| Module | Event | Recipients |
|---|---|---|
| FlowForge | Request reaches a step (submitted, or the previous step approved) | Holders of that step's position |
| FlowForge | Request approved or rejected | Creator |
| FlowForge | Request withdrawn or cancelled (P8-6) | Holders of the current step's position |
| FlowForge | Waiting too long at a step (configurable, e.g. 48 h; once per step) | Manager of the step's position; recorded on the request so they can open it (ADR-013 amendment, as incident escalations in P3-2) |
| IncidentHub | Assigned | New assignee, unless they assigned themselves |
| IncidentHub | Comment, resolved, reopened | Reporter and assignee, minus the actor |
| IncidentHub | SLA breached or escalated | Assignee and holders of the escalated-to position (P3-2 routing) |
| StockPilot | Low stock: the balance crosses below the reorder level | Holders of that warehouse's responsible positions |
| Core | Registration waiting | Admins (approving registrations is their job) |
| Core | Registration approved; position assigned | That user |
| DevGate | Quota passes 80 % or 100 %; a rotated key's grace period ends soon | The client's owner |

**Building blocks:** a Notifications module in its own schema (ADR-003) with a contract in `Contracts/Notifications`; a transactional outbox in BuildingBlocks, so a rolled-back change sends nothing and a committed one is never lost (scope §14: the first concrete reliability need); dispatch and email sending on `PeriodicJobs`, idempotent on (event, user); SMTP to Mailpit; in the web app, a bell with the unread count (refreshed every 60 s), a Notifications page, mark read, and email preferences on the profile; a "Responsible positions" picker on warehouses.

### 10.3 Slices

**Order:** the UI enhancement approved on 2026-12-12 finishes first, then P8-1. That enhancement is four slices, each merged before the next ([ADR-022](adr/ADR-022-ui-iconography-and-theming.md)):
- UI-1 Lucide icons ✅
- UI-2 Light / Dark / Match system themes ✅
- UI-3 a welcome screen after every sign-in
- UI-4 "please wait" feedback for slow saves

Phase 8 builds on it:
- A4's named grid overlay sits beside UI-4's global activity bar.
- P8-2's bell takes its icon from `layout/icons.tsx`.
- Every new screen is checked in both colour schemes by the e2e accessibility suite.

| Slice | Content |
|---|---|
| P8-1 | Quick wins A1–A6 |
| P8-2 | Notifications foundation: module, outbox, dispatcher, recipient resolver, in-app API, bell and page; FlowForge events first. ADR-023 |
| P8-3 | Email channel and preferences; Core events (registrations, positions) |
| P8-4 | IncidentHub events; "waiting too long" escalation for requests through the reporting line (ADR-013 amendment) |
| P8-5 | Warehouse responsible positions and low-stock alerts; DevGate owner alerts |
| P8-6 | Cancel, withdraw and resubmit a request, with its notifications |
| P8-7 | OpenTelemetry and business metrics, including outbox lag and email failures |

Later, as needed: re-routing and delegation, Keycloak sync on deactivation, quota enforcement, a wider external API, the production track, module extraction.

**How "C hears nothing" is proved:** an integration test where A raises order D, B's position approves it, and C is an approver elsewhere and an inventory operator. On submit only B is notified; on approval only A; C's list stays empty and C's request for A's notification gets 404. The outbox is tested for rollback (nothing sent) and double dispatch (nothing duplicated). Playwright checks the bells (B 1, C 0) and Mailpit (an email to B, none to C).
