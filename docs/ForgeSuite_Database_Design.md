# ForgeSuite — Database Design & EF Core Model

*For the development team: what to build in SQL Server and EF Core. It covers master data, module tables, shared cross-functional tables, ER diagrams, constraints, indexes, and EF Core configuration patterns.*

Related: [Engineering Guide](ForgeSuite_Overview_TechnicalTeam.md) · [Implementation Plan](ForgeSuite_Implementation_Plan.md) · [ADR-003](adr/ADR-003-schema-per-module.md)

---

## 1. Design rules

| # | Rule | Why |
|---|---|---|
| 1 | **One SQL schema and one DbContext per module**: `core`, `flowforge`, `stockpilot`, `incidenthub`, `devgate` | Explicit data ownership; a module can be extracted later without redesign |
| 2 | **No foreign keys across schemas.** Cross-module references are plain ID columns, checked by the application through contracts | Keeps modules independently deployable |
| 3 | **Master data lives in tables; lifecycle states live in C# enums** stored as strings | Admins can add a warehouse without a deploy. Adding a *status* changes behavior, so it needs code |
| 4 | **No hard deletes.** Masters have `IsActive`; transactions and history are append-only | Auditability; `DeleteBehavior.Restrict` everywhere |
| 5 | **Every contested row has a `RowVersion`** | Optimistic concurrency ([ADR-004](adr/ADR-004-optimistic-concurrency.md)): 412 on a stale `If-Match`, 409 on a race at save |
| 6 | **All timestamps are UTC** and named `*AtUtc` | No time-zone ambiguity in SLA math |
| 7 | **Key types:** `int` for masters, `Guid` for aggregates, `long` for append-only logs | Small, readable master IDs; non-guessable aggregate IDs; compact logs |

### Type mapping used in the diagrams

| Diagram type | SQL Server type | C# type |
|---|---|---|
| `int` / `long` | `int` / `bigint` | `int` / `long` |
| `guid` | `uniqueidentifier` (EF generates sequential GUIDs) | `Guid` |
| `string` | `nvarchar(n)`, length in §8 | `string` |
| `decimal` | `decimal(18,3)` | `decimal` |
| `bool` | `bit` | `bool` |
| `datetime` | `datetimeoffset` | `DateTimeOffset` (always UTC, `*AtUtc`; the code chose this over `datetime2`, ISSUE-005) |
| `enum` | `nvarchar(30)` via string conversion | C# `enum` |
| `rowversion` | `rowversion` | `byte[]` |
| `binary` | `varbinary(32)` | `byte[]` |

---

## 2. Table inventory

### 2.1 Master tables (reference and configuration data)

Managed by admins through the UI or API, seeded with deterministic IDs, and deactivated rather than deleted.

| # | Master | Schema | Purpose | Seed examples |
|---|---|---|---|---|
| M1 | `Departments` | core | Organisational unit, a tree via `ParentDepartmentId` (ADR-009) | IT → Infrastructure, Finance |
| M1b | `Positions` | core | Seats in a department's hierarchy, reporting to other positions | Infra Engineer → Infra Team Lead → IT Manager → Head of IT |
| M2 | `Roles` | core | Authorization roles | Requester, Approver, InventoryOperator, SupportAgent, Admin |
| M3 | `AppUsers` | core | Local profile of an authenticated user | Demo users, one per role |
| M4 | `RequestTypes` | flowforge | Kind of business request; `RequiresStock` triggers the cross-module flow | General, Purchase, StockRequest (RequiresStock = true), Access |
| M5 | `UnitsOfMeasure` | stockpilot | Unit for product quantities | EA (each), BOX, KG, L |
| M6 | `ProductCategories` | stockpilot | Product grouping | Electronics, Furniture, Consumables |
| M7 | `Products` | stockpilot | Item master (SKU) | LAP-001 Laptop, CHR-001 Office chair |
| M8 | `Warehouses` | stockpilot | Stock locations | WH-PUN Pune, WH-MUM Mumbai |
| M9 | `AdjustmentReasons` | stockpilot | Why stock was manually corrected | Damaged, Lost, Found, CountCorrection |
| M10 | `IncidentCategories` | incidenthub | Incident classification | Application, Infrastructure, Inventory, Security |
| M11 | `SlaPolicies` | incidenthub | Response and resolution targets per priority (and optionally category) | P1 15 min / 4 h · P2 30 min / 8 h · P3 4 h / 3 d · P4 1 d / 5 d |
| M12 | `EscalationLevels` | incidenthub | When to escalate, as a percentage of the SLA target elapsed | 1 Warning @ 80 % · 2 Breached @ 100 % · 3 Critical @ 150 % |
| M13 | `ApiScopes` | devgate | Permissions grantable to external clients | stock.read, stock.reserve, requests.read, incidents.create, usage.read |
| M14 | `RateLimitPolicies` | devgate | Request volume and time window | Basic 60/min · Standard 600/min · Premium 3000/min |
| M15 | `SubscriptionPlans` | devgate | Commercial plan that links to a rate-limit policy | Free → Basic · Standard → Standard · Enterprise → Premium |

### 2.2 Transactional tables (business data)

| Schema | Table | Description |
|---|---|---|
| flowforge | `BusinessRequests` | The request aggregate and its lifecycle |
| flowforge | `RequestLines` | Stock lines for `StockRequest` type requests (replaces the optional Order/OrderLine) |
| stockpilot | `InventoryBalances` | On-hand and reserved quantity per product per warehouse |
| stockpilot | `StockReservations` | Stock held for a reference (for example a FlowForge request) |
| stockpilot | `StockTransfers` | Header for a warehouse-to-warehouse transfer |
| incidenthub | `Incidents` | Incident aggregate with snapshot SLA deadlines |
| incidenthub | `IncidentComments` | Discussion on an incident |
| devgate | `ApiClients` | Registered external applications |
| devgate | `ApiClientScopes` | Scopes granted to a client |
| devgate | `ApiClientSubscriptions` | Plan assigned to a client over time |
| devgate | `ApiCredentials` | API keys (hash only) |

### 2.3 Ledger, history and audit tables (append-only)

| Schema | Table | Description |
|---|---|---|
| flowforge | `RequestHistory` | Every lifecycle action on a request |
| stockpilot | `StockMovements` | The stock ledger; one row per balance change |
| incidenthub | `IncidentStatusHistory` | Status changes |
| incidenthub | `IncidentAssignmentHistory` | Assignee changes |
| incidenthub | `EscalationRecords` | Escalations, unique per incident + target + stage |
| devgate | `ApiUsageRecords` | Per-request usage telemetry |
| devgate | `AdminAuditRecords` | Administrative actions on clients, keys, scopes and plans |

### 2.4 Cross-functional tables and objects

These are written once in BuildingBlocks and created inside each module's schema that needs them, so every module still owns its own data.

| Item | Kind | Used by | Purpose |
|---|---|---|---|
| `IdempotencyRecords` | Table | stockpilot (required), flowforge, devgate (optional) | Stores the `Idempotency-Key` and the response so it can be replayed |
| `OutboxMessages` | Table | Any module (Phase 5, only if needed) | Reliable publishing of integration events |
| `__EFMigrationsHistory` | Table | Every schema | Migrations tracked separately per module |
| `RequestNumbers`, `IncidentNumbers` | SQL `SEQUENCE` | flowforge, incidenthub | Human-readable numbers (REQ-1001, INC-1001) |
| Audit columns | Convention plus a `SaveChanges` interceptor | All aggregates | `CreatedAtUtc`, `CreatedBy`, `UpdatedAtUtc`, `UpdatedBy`. **Built at Gate 2:** entities implementing `IAuditable` get `CreatedBy`/`UpdatedBy` from `AuditingInterceptor` (BuildingBlocks, every module context); the domain keeps setting the timestamps. `Guid.Empty` (`AuditActor.System`) = nobody signed in (seeders) or a row from before the columns existed. So far: `Product`, `Warehouse`. Last change only; full histories stay in history/ledger tables |
| `RowVersion` | Column convention | All contested aggregates | Optimistic concurrency |
| Check constraints | DB constraints | Quantities, SLA targets, transfers | A last line of defence behind the domain rules |

### 2.5 Enums (stored as strings, not master tables)

| Enum | Values |
|---|---|
| `RequestStatus` | Draft, PendingApproval, Approved, Rejected |
| `RequestAction` | Created, Updated, Submitted, Approved, Rejected |
| `MovementType` | Receipt, Issue, AdjustmentIn, AdjustmentOut, TransferOut, TransferIn, Reserve, Release, Consume, Expire |
| `ReservationStatus` | Active, Released, Consumed, Expired |
| `IncidentStatus` | New, Assigned, InProgress, Resolved, Closed |
| `IncidentPriority` | P1Critical, P2High, P3Medium, P4Low |
| `SlaTargetType` | Response, Resolution |
| `EscalationTrigger` | System, Manual |
| `RateLimitAlgorithm` | FixedWindow, SlidingWindow, TokenBucket |
| `AdminAuditAction` | ClientCreated, ClientUpdated, KeyIssued, KeyRevoked, KeyRotated, ScopesChanged, PlanChanged |
| ~~`IdempotencyStatus`~~ | Dropped by ADR-005: the record commits with the command, so a committed record is always complete |

---

## 3. ER diagram — `core` (identity and organisation)

```mermaid
erDiagram
    Department ||--o{ Department : "parent of"
    Department ||--o{ Position : "contains"
    Position ||--o{ Position : "manages (ReportsTo)"
    Position ||--o{ PositionAssignment : "held via"
    AppUser ||--o{ PositionAssignment : "holds"

    Department {
        int Id PK
        string Code UK
        string Name
        int ParentDepartmentId FK "nullable, self"
        bool IsActive
    }
    Position {
        int Id PK
        int DepartmentId FK
        string Title
        int Rank "seniority, higher = more senior"
        int ReportsToPositionId FK "nullable, self"
        bool IsActive
    }
    PositionAssignment {
        int Id PK
        guid UserId FK
        int PositionId FK
        bool IsPrimary "one active primary per user"
        datetimeoffset StartsOnUtc
        datetimeoffset EndsOnUtc "nullable = active"
    }
    AppUser {
        guid Id PK
        string ExternalSubjectId UK "sub claim from identity provider"
        string DisplayName
        string Email UK "nullable, filtered unique"
        bool IsActive
        datetimeoffset CreatedAtUtc
        datetimeoffset LastSeenAtUtc "nullable"
    }
```

> **Decided in [ADR-001](adr/ADR-001-identity-and-roles.md):** JWT tokens from an external provider (a local Keycloak in development since [ADR-011](adr/ADR-011-keycloak-for-development.md); `dotnet user-jwts` before that). The `Core` module owns this schema. `AppUser` is created just in time on a user's first request, keyed by `ExternalSubjectId` (the token's `sub`). **Roles come from the token's `role` claim, so `Role` and `UserRole` are not built yet**; add them only if ForgeSuite ever has to manage roles itself. **Organisation ([ADR-009](adr/ADR-009-organization-model.md)):** departments form a tree; positions form the reporting hierarchy; users hold positions through assignments (several allowed, exactly one active primary, enforced by filtered unique indexes). A user's department comes from their assignment's position, so `AppUser` has no `DepartmentId`.

---

## 4. ER diagram — `flowforge`

```mermaid
erDiagram
    RequestType ||--o{ BusinessRequest : "classifies"
    BusinessRequest ||--o{ RequestLine : "contains (Phase 5)"
    BusinessRequest ||--o{ RequestApprovalStep : "routed into"
    BusinessRequest ||--o{ RequestHistory : "records"
    ApprovalFlow ||--o{ ApprovalFlowStep : "defines"
    RequestType ||--o{ ApprovalFlowRule : "matched by"

    RequestType {
        int Id PK
        string Code UK
        string Name
        bool RequiresStock
        bool IsActive
    }
    BusinessRequest {
        guid Id PK
        long RequestNumber UK "planned: from SEQUENCE, shown as REQ-n"
        int RequestTypeId FK
        string Title "200"
        string Description "4000"
        decimal Amount "nullable, one currency"
        enum Priority
        enum Status "RequestStatus"
        guid CreatedBy "core.AppUser, no FK"
        int RaisedFromAssignmentId "nullable, core, no FK"
        int DepartmentId "nullable, snapshot, no FK"
        string ApprovalFlowKey "nullable"
        int ApprovalFlowVersion "nullable"
        datetime CreatedAtUtc
        datetime UpdatedAtUtc
        datetime SubmittedAtUtc "nullable"
        rowversion RowVersion "ADR-004"
    }
    RequestApprovalStep {
        int Id PK
        guid BusinessRequestId FK
        int StepNumber
        string Name
        int ApproverPositionId "core.Position, no FK"
        enum Status "Waiting, Pending, Approved, Rejected, Skipped"
        guid DecidedBy "nullable"
        datetime DecidedAtUtc "nullable"
        string Comment "nullable, required on reject"
        string Note "how the approver was found"
    }
    ApprovalFlow {
        int Id PK
        string Key "UK with Version"
        int Version
        string Name
        bool IsCurrent
        bool IsActive
        rowversion RowVersion
    }
    ApprovalFlowStep {
        int Id PK
        int ApprovalFlowId FK
        int StepNumber
        enum Kind "ReportingLine, UpToRank, FixedPosition"
        int LevelsUp "nullable"
        int MinRank "nullable"
        int PositionId "nullable"
    }
    ApprovalFlowRule {
        int Id PK
        int EvaluationOrder "UK among active"
        string FlowKey
        int DepartmentId "nullable, sub-tree"
        int RequestTypeId FK "nullable"
        decimal MinAmount "nullable, inclusive"
        decimal MaxAmount "nullable, exclusive"
        enum Priority "nullable"
        bool IsActive
        rowversion RowVersion
    }
    RequestLine {
        int Id PK
        guid BusinessRequestId FK
        int LineNumber
        guid ProductId "stockpilot.Product, no FK"
        guid WarehouseId "stockpilot.Warehouse, no FK"
        decimal Quantity
        guid ReservationId "nullable, stockpilot.StockReservation"
    }
    RequestHistory {
        long Id PK
        guid BusinessRequestId FK
        enum Action "Created, Updated, Submitted, StepApproved, Approved, Rejected"
        enum FromStatus "nullable"
        enum ToStatus
        int StepNumber "nullable"
        guid ActorId
        string Comment "nullable"
        string Details "nullable, e.g. which flow routed it"
        datetime OccurredAtUtc
    }
```

**Decisions are per step** (since multi-step approval, ADR-010): `RequestApprovalSteps` holds who decided, when, and the comment. The earlier request-level `DecisionBy` / `DecisionAtUtc` / `DecisionComment` would duplicate that, so they were dropped from the design. `RequestHistory` is written by the request itself in the same transaction as each change (Slice D).

**Built in Phase 5 · P5-1, decisions 2026-11-10 ([ADR-008](adr/ADR-008-cross-module-approval-reservation.md)):** `RequestLines` (migration `AddRequestLines`) as above, with an `int` identity key and a `LineNumber` (1, 2, 3… as listed). Unique `(BusinessRequestId, LineNumber)` and `(BusinessRequestId, ProductId, WarehouseId)`: one line per product and warehouse. `Quantity` is `decimal(18,3)` like StockPilot's, with `CK_RequestLines_Quantity` (> 0). Lines cascade with the request: a draft's lines are replaced as a whole. Only request types with `RequiresStock` (`STOCK`) may have them; product and warehouse are checked through StockPilot's `IInventoryCatalog` contract, not by a foreign key. `ReservationId` stays null until P5-2.

---

## 5. ER diagram — `stockpilot`

```mermaid
erDiagram
    ProductCategory ||--o{ Product : "groups"
    UnitOfMeasure ||--o{ Product : "measures"
    Product ||--o{ InventoryBalance : "stocked as"
    Warehouse ||--o{ InventoryBalance : "holds"
    Product ||--o{ StockMovement : "moved"
    Warehouse ||--o{ StockMovement : "at"
    Product ||--o{ StockReservation : "reserved"
    Warehouse ||--o{ StockReservation : "from"
    Product ||--o{ StockTransfer : "transferred"
    Warehouse ||--o{ StockTransfer : "source"
    Warehouse ||--o{ StockTransfer : "destination"
    StockTransfer |o--|{ StockMovement : "produces out and in"
    StockReservation |o--o{ StockMovement : "produces"
    AdjustmentReason |o--o{ StockMovement : "explains"

    UnitOfMeasure {
        int Id PK
        string Code UK
        string Name
        bool AllowsFractions
        bool IsActive
    }
    ProductCategory {
        int Id PK
        string Code UK
        string Name
        bool IsActive
    }
    Product {
        guid Id PK
        string Sku UK
        string Name
        string Description "nullable"
        int CategoryId FK
        int UnitOfMeasureId FK
        decimal ReorderThreshold "low-stock alert level"
        bool IsActive
        datetime CreatedAtUtc
        datetime UpdatedAtUtc
        rowversion RowVersion
    }
    Warehouse {
        guid Id PK
        string Code UK
        string Name
        string Location "nullable"
        bool IsActive
        datetime CreatedAtUtc
        rowversion RowVersion
    }
    AdjustmentReason {
        int Id PK
        string Code UK
        string Name
        bool IsActive
    }
    InventoryBalance {
        guid Id PK
        guid ProductId FK "UK with WarehouseId"
        guid WarehouseId FK
        decimal QuantityOnHand "CHECK >= 0"
        decimal QuantityReserved "CHECK 0 to OnHand"
        datetime UpdatedAtUtc
        rowversion RowVersion
    }
    StockReservation {
        guid Id PK
        guid ProductId FK
        guid WarehouseId FK
        decimal Quantity "CHECK > 0"
        enum Status "ReservationStatus"
        string ReferenceType "e.g. FlowForgeRequest"
        guid ReferenceId
        datetime ExpiresAtUtc "nullable"
        guid CreatedBy
        datetime CreatedAtUtc
        datetime ClosedAtUtc "nullable"
        rowversion RowVersion
    }
    StockTransfer {
        guid Id PK
        guid ProductId FK
        guid FromWarehouseId FK
        guid ToWarehouseId FK "CHECK differs from source"
        decimal Quantity "CHECK > 0"
        string Note "nullable"
        guid CreatedBy
        datetime CreatedAtUtc
    }
    StockMovement {
        long Id PK
        guid ProductId FK
        guid WarehouseId FK
        enum MovementType
        decimal Quantity "CHECK > 0, always positive"
        decimal OnHandAfter "snapshot"
        decimal ReservedAfter "snapshot"
        guid TransferId FK "nullable"
        guid ReservationId FK "nullable"
        int AdjustmentReasonId FK "nullable"
        string ReferenceType "nullable"
        string ReferenceId "nullable"
        guid ActorId
        datetime OccurredAtUtc
    }
```

**Ledger rule:** the direction comes from `MovementType`, not the sign of `Quantity`. A transfer writes exactly two movements (`TransferOut` at the source, `TransferIn` at the destination) and updates both balances in **one transaction**.

**Built in Phase 2 · P2-1 (catalog), decisions 2026-10-31:**
- `Product.Sku` and `Warehouse.Code` are stored trimmed and upper case (letters, digits, single hyphens; 2–32 / 2–16 characters). **SKU and `UnitOfMeasureId` can't change after creation**: movements and other systems refer to the SKU, and changing the unit would change what existing quantities mean. Fix a wrong one by deactivating and creating a new product.
- Quantities and `ReorderThreshold` are `decimal(18,3)`; whole-number units (`EA`, `BOX`) also refuse fractions in the domain. `CK_Products_ReorderThreshold` keeps the threshold ≥ 0.
- `Warehouse` also has `UpdatedAtUtc` (not in the diagram above). Both tables gained `CreatedBy` and `UpdatedBy` at Gate 2 (migration `AddCatalogAuditColumns`, existing rows backfilled with `Guid.Empty`); the movement ledger (P2-2) records the actor of every stock change.
- Reference data (`UnitsOfMeasure`, `ProductCategories`, `AdjustmentReasons`) is seeded by the migration with fixed ids and read-only through the API for now.
- **P2-2 (ledger):** balances change only through single guarded `UPDATE … OUTPUT` statements ([ADR-015](adr/ADR-015-inventory-ledger-guarded-updates.md)); `InventoryBalances` has **no** row version. `StockMovements` stores one free-text `Reference` (≤ 64, e.g. `PO-1234`) and a `Note` (≤ 500) instead of `ReferenceType`/`ReferenceId`; `TransferId` and `ReservationId` arrive with transfers (P2-4) and reservations (P2-5). Extra check: `OnHandAfter >= 0 AND ReservedAfter >= 0`. Low stock = an active product's total available quantity across warehouses ≤ its `ReorderThreshold`.
- **P2-4 (transfers):** `StockTransfers` as above, except `CreatedBy`/`CreatedAtUtc` are `ActorId`/`OccurredAtUtc` (like movements) and a `Reference` (≤ 64) was added. `StockMovements.TransferId` is a nullable FK with a filtered index; check `CK_StockMovements_Transfer`: transfer types have a `TransferId`, other types never do. Transfers are instant (out and in in one transaction), one product each; a discontinued product can be transferred (it relocates stock). Both balances are changed in warehouse-id order to avoid deadlocks ([ADR-015 amendment](adr/ADR-015-inventory-ledger-guarded-updates.md)).
- **P2-5a (reservations):** `StockReservations` as above, except: a free-text `Reference` (≤ 64) and `Note` instead of `ReferenceType`/`ReferenceId` (structured references arrive with Phase 5, ADR-008); `ActorId` instead of `CreatedBy`; a `ClosedById`; **no `RowVersion`**: the status changes only through a guarded `UPDATE … WHERE Status = 'Active'` ([ADR-015 amendment](adr/ADR-015-inventory-ledger-guarded-updates.md)). Checks: `Quantity > 0`; Active ⇔ no `ClosedAtUtc`/`ClosedById`. `ExpiresAtUtc` is optional, in the future and ≤ 90 days ahead. Consume takes the whole reservation. `StockMovements.ReservationId` (filtered index) with `CK_StockMovements_Reservation`: Reserve/Release/Consume/Expire, and only they, carry one. The expiry job is P2-5b.
- **P5-2 (approval reserves, [ADR-008](adr/ADR-008-cross-module-approval-reservation.md)):** the structured reference arrived as `SourceType` (≤ 32, e.g. `flowforge.request`), `SourceId` and `SourceLine` (migration `AddReservationSource`), all three or none (`CK_StockReservations_Source`, line ≥ 1). `UX_StockReservations_ActiveSource` is unique on the three, **filtered to active holds** (`[Status] = N'Active' AND [SourceId] IS NOT NULL`): one active hold per source line, so a repeated or racing reserve can't hold twice, while a released hold doesn't block reserving again. It also serves "the holds of one request". Request lines store the reservation id in `RequestLines.ReservationId` (no FK across schemas).
- **P2-5b (background jobs, [ADR-016](adr/ADR-016-background-jobs-in-process.md)):** the expiry job reads `IX_StockReservations_ExpiresAtUtc` (filtered: Active, has an expiry), oldest first, and ends each reservation with the guarded close (`Expire` movement; `ClosedById` = the reservation's creator). The idempotency purge deletes `IdempotencyRecords` with `ExpiresAtUtc <= now` in `DELETE TOP (n)` batches (index `IX_IdempotencyRecords_ExpiresAtUtc`).
- Product search: `LIKE '%term%'` on SKU or name (EF Core escapes `%`, `_` and `[` in the term), ordered by SKU, offset paging. Fine at catalog size; see learning note SQL L2-03 for when to change it.

---

## 6. ER diagram — `incidenthub`

```mermaid
erDiagram
    IncidentCategory ||--o{ Incident : "classifies"
    IncidentCategory |o--o{ SlaPolicy : "specialises"
    SlaPolicy |o--o{ Incident : "applied to"
    Incident ||--o{ IncidentStatusHistory : "status log"
    Incident ||--o{ IncidentAssignmentHistory : "assignment log"
    Incident ||--o{ IncidentComment : "discussed in"
    Incident ||--o{ EscalationRecord : "escalated by"
    EscalationLevel ||--o{ EscalationRecord : "stage"

    IncidentCategory {
        int Id PK
        string Code UK
        string Name
        bool IsActive
    }
    SlaPolicy {
        int Id PK
        enum Priority "IncidentPriority"
        int CategoryId FK "nullable, null means default for priority"
        int ResponseTargetMinutes "CHECK > 0"
        int ResolutionTargetMinutes "CHECK >= response"
        bool IsEnabled
        datetime EffectiveFromUtc
    }
    EscalationLevel {
        int Id PK
        int Stage UK
        string Name
        int TriggerPercent "percent of target elapsed"
        bool IsActive
    }
    Incident {
        guid Id PK
        long IncidentNumber UK "from SEQUENCE, shown as INC-n"
        string Title
        string Description
        int CategoryId FK
        enum Priority
        enum Status "IncidentStatus"
        guid ReportedBy
        guid AssigneeId "nullable"
        int SlaPolicyId FK "nullable"
        datetime ResponseDueAtUtc "snapshot at creation"
        datetime ResolutionDueAtUtc "snapshot at creation"
        datetime FirstRespondedAtUtc "nullable"
        datetime ResolvedAtUtc "nullable"
        datetime ClosedAtUtc "nullable"
        string SourceModule "nullable, e.g. StockPilot"
        string SourceReference "nullable"
        datetime CreatedAtUtc
        datetime UpdatedAtUtc
        rowversion RowVersion
    }
    IncidentStatusHistory {
        long Id PK
        guid IncidentId FK
        enum FromStatus "nullable"
        enum ToStatus
        guid ActorId
        string Note "nullable"
        datetime OccurredAtUtc
    }
    IncidentAssignmentHistory {
        long Id PK
        guid IncidentId FK
        guid PreviousAssigneeId "nullable"
        guid NewAssigneeId "nullable"
        guid ActorId
        datetime OccurredAtUtc
    }
    IncidentComment {
        long Id PK
        guid IncidentId FK
        guid AuthorId
        string Body
        datetime CreatedAtUtc
    }
    EscalationRecord {
        long Id PK
        guid IncidentId FK "UK with TargetType and Stage"
        enum TargetType "SlaTargetType"
        int EscalationLevelId FK
        int Stage
        datetime DueAtUtc
        datetime EscalatedAtUtc
        enum TriggeredBy "EscalationTrigger"
        guid ActorId "nullable for System"
        string Action
    }
```

**SLA snapshot:** the deadlines are copied onto the incident when it's created, so a later policy change doesn't move existing deadlines. If the priority changes, recalculate and log it in the status history.

**Built in Phase 3 · P3-1a, decisions 2026-11-03 ([ADR-017](adr/ADR-017-incident-lifecycle-and-sla.md)):**
- Tables so far: `IncidentCategories`, `SlaPolicies`, `EscalationLevels` (seeded, fixed ids), `Incidents`, `IncidentStatusHistory`. Comments, assignment history and escalation records arrive with P3-1b/P3-2.
- `IncidentNumber` defaults to `NEXT VALUE FOR incidenthub.IncidentNumbers` (starts at 1001, unique index); EF reads it back after the insert.
- **Deadlines are nullable:** with no applicable policy an incident has no SLA (`SlaPolicyId`, both deadlines null). `CK_Incidents_Deadlines`: both or neither, and resolution ≥ response. The check spells out `IS NOT NULL` on both, because a CHECK lets UNKNOWN through (`NULL >= x`).
- `SlaPolicies` checks: response > 0, resolution ≥ response; filtered unique index `(Priority, CategoryId) WHERE IsEnabled = 1`. Seed: the four defaults above plus a Security override for P2 (15 min / 4 h).
- `Incidents` also has `IAuditable` `CreatedBy`/`UpdatedBy`, `RowVersion`, and indexes `(ReportedBy, CreatedAtUtc DESC)`, `AssigneeId` (filtered), `(Status, ResolutionDueAtUtc)`.
- `IncidentStatusHistory` is append-only (identity `Id`, `Restrict` FK); its first line is `null → New` ("Reported").
- **P3-1b (lifecycle), migration `AddIncidentLifecycle`:** `IncidentAssignmentHistory` (`PreviousAssigneeId` nullable, `NewAssigneeId`, `ActorId`, `OccurredAtUtc`; index `(IncidentId, OccurredAtUtc)`) and `IncidentComments` (`AuthorId`, `Body` ≤ 4000 with `CK_IncidentComments_Body` `LEN > 0`, `CreatedAtUtc`; index `(IncidentId, CreatedAtUtc)`), both append-only with `Restrict` FKs. A triage is recorded in the status history with from = to and a note naming the change. Adding a comment doesn't touch the `Incidents` row (its `RowVersion` and ETag stay).
- **P3-2 (escalation), migration `AddEscalationRecords`:** `EscalationRecords` as in the diagram, with `DueAtUtc` nullable (a manual escalation of an incident without an SLA), `ActorId` nullable and `TargetPositionId` (nullable: the support queue) instead of a free-text target. Checks: `Stage > 0`; `CK_EscalationRecords_Actor` (System ⇔ no actor). **Unique `(IncidentId, TargetType, Stage)`** makes repeated and parallel job runs idempotent (red-proved: without it, three parallel runs wrote 18 records per incident instead of 6). Filtered index on `TargetPositionId` for "escalated to my positions". Append-only.
- **P5-3 (incidents from other modules, [ADR-008](adr/ADR-008-cross-module-approval-reservation.md)), migration `AddIncidentSource`:** the `SourceModule` (≤ 32) and `SourceReference` (≤ 64) columns that `InitialCreate` reserved are now used (e.g. `flowforge.request` and the request id). `CK_Incidents_Source`: both or neither. `UX_Incidents_OpenSource`: unique `(SourceModule, SourceReference)` **where `Status <> 'Closed'` and a source is set**, so one incident per source until it's Closed; repeats become comments.

---

## 7. ER diagram — `devgate`

```mermaid
erDiagram
    RateLimitPolicy ||--o{ SubscriptionPlan : "enforced by"
    SubscriptionPlan ||--o{ ApiClientSubscription : "assigned as"
    ApiClient ||--o{ ApiClientSubscription : "subscribes"
    ApiClient ||--o{ ApiClientScope : "granted"
    ApiScope ||--o{ ApiClientScope : "grants"
    ApiClient ||--o{ ApiCredential : "owns"
    ApiCredential |o--o| ApiCredential : "replaced by"
    ApiClient ||--o{ ApiUsageRecord : "generates"
    ApiCredential |o--o{ ApiUsageRecord : "used in"

    ApiScope {
        int Id PK
        string Name UK "e.g. stock.read"
        string Description
        bool IsActive
    }
    RateLimitPolicy {
        int Id PK
        string Code UK
        enum Algorithm "RateLimitAlgorithm"
        int PermitLimit "CHECK > 0"
        int WindowSeconds "CHECK > 0"
        bool IsActive
    }
    SubscriptionPlan {
        int Id PK
        string Code UK
        string Name
        int RateLimitPolicyId FK
        long MonthlyQuota "nullable, null means unlimited"
        bool IsActive
    }
    ApiClient {
        guid Id PK
        string Name UK
        string Description "nullable"
        guid OwnerUserId "core.AppUser, no FK"
        string ContactEmail
        bool IsActive
        datetime CreatedAtUtc
        datetime UpdatedAtUtc
        rowversion RowVersion
    }
    ApiClientSubscription {
        guid Id PK
        guid ApiClientId FK "UK where IsActive"
        int SubscriptionPlanId FK
        datetime StartsAtUtc
        datetime EndsAtUtc "nullable"
        bool IsActive
    }
    ApiClientScope {
        guid ApiClientId PK, FK
        int ApiScopeId PK, FK
        guid GrantedBy
        datetime GrantedAtUtc
    }
    ApiCredential {
        guid Id PK
        guid ApiClientId FK
        string KeyId UK "public part, indexed lookup"
        binary SecretHash "HMAC-SHA256, never plaintext"
        string Hint "last 4 chars for display"
        datetime CreatedAtUtc
        guid CreatedBy
        datetime ExpiresAtUtc "nullable"
        datetime RevokedAtUtc "nullable"
        guid RevokedBy "nullable"
        string RevokeReason "nullable"
        guid ReplacedByCredentialId FK "nullable, rotation"
        datetime LastUsedAtUtc "nullable"
    }
    ApiUsageRecord {
        long Id PK
        guid ApiClientId FK
        guid ApiCredentialId FK "nullable"
        string HttpMethod
        string RouteTemplate "template, never the raw URL"
        int StatusCode
        int DurationMs
        int Units
        datetime OccurredAtUtc
    }
    AdminAuditRecord {
        long Id PK
        enum Action "AdminAuditAction"
        string EntityType
        string EntityId
        guid ActorId
        string Details "JSON, no secrets"
        string CorrelationId
        datetime OccurredAtUtc
    }
```


**Built in Phase 4 · P4-1, decisions 2026-11-06 ([ADR-006](adr/ADR-006-api-key-format-and-storage.md)):**
- Tables: `ApiScopes`, `RateLimitPolicies`, `SubscriptionPlans` (seeded: scopes stock.read, stock.reserve, requests.read, incidents.create, usage.read; policies BASIC 60/min fixed window, STANDARD 600/min sliding window, PREMIUM 3000/min token bucket; plans FREE 10,000/month, STANDARD 1,000,000/month, ENTERPRISE unlimited), `ApiClients` (+ `IAuditable`, `RowVersion`; `Name` unique), `ApiClientScopes` (PK client + scope; a removed grant is a deleted row, recorded in the audit), `ApiClientSubscriptions` (filtered unique `ApiClientId WHERE IsActive = 1`; `CK_ApiClientSubscriptions_Active`: active ⇔ no end), `ApiCredentials`, `AdminAuditRecords`.
- `ApiCredentials`: `KeyId` char(12) unique, `SecretHash` binary(32) (HMAC-SHA256 with the pepper), `Hint` char(4), `RowVersion` (two revokes at once: one wins), `CK_ApiCredentials_Revoked` (revoked ⇔ revoked by). Status (Active / Retiring / Expired / Revoked) is derived, not stored.
- `AdminAuditRecords` also has `ApiClientId` (index with `OccurredAtUtc`) for "this client's trail"; actions add `ClientDeactivated` and `ClientReactivated`. `Details` ≤ 2000, JSON, never a secret.
- `ApiUsageRecords` arrives with P4-3 (below).

**P4-2 (key authentication, scopes, rate limits, [ADR-018](adr/ADR-018-external-api-authentication-and-rate-limits.md)): no migration.** Every external call reads `ApiCredentials` by the unique `KeyId` index, with its client, granted scope names and the active plan's `RateLimitPolicies` row, in one query. `LastUsedAtUtc` is set by a guarded `UPDATE … WHERE LastUsedAtUtc IS NULL OR LastUsedAtUtc <= now − 1 min` (at most once a minute per key; it bumps `RowVersion`). Rate-limit counters are kept in memory, not in the database.

**P4-3 (usage), migration `AddApiUsageRecords`:** `ApiUsageRecords` as in the diagram: `Id` bigint identity, `HttpMethod` varchar(10), `RouteTemplate` nvarchar(200) (the endpoint's template, never the raw URL), checks `CK_ApiUsageRecords_StatusCode` (100–599) and `CK_ApiUsageRecords_Counts` (duration and units ≥ 0). Indexes: `(ApiClientId, OccurredAtUtc DESC)` for reports, `OccurredAtUtc` for the purge, and `ApiCredentialId` (EF's foreign-key convention; one more index to maintain per insert, accepted). Written in batches by a background writer; `Units` 0 for a 429. Retention: 90 days (`DevGate:UsageRetentionDays`), purged hourly in batches of 5,000; no daily rollup yet.

---

## 8. ER diagram — cross-functional tables (one per owning schema)

```mermaid
erDiagram
    IdempotencyRecord {
        long Id PK
        string Scope "UK with Key: caller id plus operation"
        string Key "Idempotency-Key header"
        binary RequestHash "SHA-256 of path plus bound arguments"
        int ResponseStatusCode "set before commit"
        string ResponseBody "nullable, JSON"
        string ResponseLocation "nullable, replayed Location header"
        datetime CreatedAtUtc
        datetime ExpiresAtUtc "default 24h"
    }
    OutboxMessage {
        guid Id PK
        string Type "e.g. RequestApproved.v1"
        string Payload "JSON"
        string CorrelationId
        datetime OccurredAtUtc
        datetime ProcessedAtUtc "nullable"
        int Attempts
        string LastError "nullable"
    }
```

Same key with the same `RequestHash`: replay the stored response. Same key with a different hash: return `422`. **Amended by [ADR-005](adr/ADR-005-idempotency-key.md):** the record is inserted and completed in the **same transaction** as the command, so there is no `InProgress` state (a crash rolls back both, and the retry runs again). A duplicate arriving mid-flight waits on the unique index, then replays. Only 2xx responses are stored.

---

## 9. Cross-module logical references (no database FKs)

Dotted lines are ID columns only. Integrity is checked in the application layer through module contracts.

```mermaid
erDiagram
    AppUser ||..o{ BusinessRequest : "CreatedBy, DecisionBy"
    AppUser ||..o{ Incident : "ReportedBy, AssigneeId"
    AppUser ||..o{ ApiClient : "OwnerUserId"
    AppUser ||..o{ StockMovement : "ActorId"
    Product ||..o{ RequestLine : "ProductId"
    Warehouse ||..o{ RequestLine : "WarehouseId"
    StockReservation |o..o| RequestLine : "ReservationId"
    BusinessRequest |o..o{ StockReservation : "ReferenceId"
    StockReservation |o..o{ Incident : "SourceReference on failure"
    ApiClient |o..o{ StockReservation : "CreatedBy when external"

    AppUser {
        guid Id PK
    }
    BusinessRequest {
        guid Id PK
    }
    RequestLine {
        guid Id PK
        guid ProductId
        guid WarehouseId
        guid ReservationId
    }
    Product {
        guid Id PK
    }
    Warehouse {
        guid Id PK
    }
    StockReservation {
        guid Id PK
        guid ReferenceId
    }
    StockMovement {
        long Id PK
        guid ActorId
    }
    Incident {
        guid Id PK
        string SourceReference
    }
    ApiClient {
        guid Id PK
        guid OwnerUserId
    }
```

---

## 10. Field lengths (string defaults)

| Column pattern | Length |
|---|---|
| `Code`, `Sku`, `KeyId` | 30 / 50 / 32 |
| `Name`, `DisplayName` | 100 |
| `Title` | 200 |
| `Description`, `Body` | 4000 |
| `Comment`, `Note`, `RevokeReason`, `Action` | 1000 |
| `Email`, `ContactEmail` | 256 |
| `ExternalSubjectId` | 200 |
| `ReferenceType`, `SourceModule`, `EntityType`, `HttpMethod` | 50 / 50 / 100 / 10 |
| `RouteTemplate` | 300 |
| `Scope`, `Key` (idempotency) | 200 / 100 |
| `ResponseBody`, `Payload`, `Details` | `nvarchar(max)` |
| enums | 30 |

---

## 11. Constraints and indexes

### Unique constraints

| Table | Columns | Note |
|---|---|---|
| All masters | `Code` (or `Name`) | |
| `core.AppUsers` | `ExternalSubjectId`, `Email` | |
| `flowforge.BusinessRequests` | `RequestNumber` | |
| `stockpilot.Products` | `Sku` | |
| `stockpilot.Warehouses` | `Code` | |
| `stockpilot.InventoryBalances` | `(ProductId, WarehouseId)` | One balance row per product per warehouse |
| `incidenthub.Incidents` | `IncidentNumber` | |
| `incidenthub.SlaPolicies` | `(Priority, CategoryId)` filtered `IsEnabled = 1` | SQL Server allows one NULL, which gives one default policy per priority |
| `incidenthub.EscalationRecords` | `(IncidentId, TargetType, Stage)` | **Makes escalation idempotent** |
| `devgate.ApiCredentials` | `KeyId` | |
| `devgate.ApiClientSubscriptions` | `ApiClientId` filtered `IsActive = 1` | One active plan per client |
| `*.IdempotencyRecords` | `(Scope, Key)` | |

### Check constraints

| Table | Constraint |
|---|---|
| `InventoryBalances` | `QuantityOnHand >= 0`, `QuantityReserved >= 0 AND QuantityReserved <= QuantityOnHand` |
| `StockMovements`, `StockReservations`, `StockTransfers`, `RequestLines` | `Quantity > 0` |
| `StockTransfers` | `FromWarehouseId <> ToWarehouseId` |
| `SlaPolicies` | `ResponseTargetMinutes > 0 AND ResolutionTargetMinutes >= ResponseTargetMinutes` |
| `EscalationLevels` | `TriggerPercent > 0` |
| `RateLimitPolicies` | `PermitLimit > 0 AND WindowSeconds > 0` |

### Query indexes

| Table | Index | Serves |
|---|---|---|
| `BusinessRequests` | `(Status, CreatedAtUtc DESC)` | Pending approvals list |
| `BusinessRequests` | `(CreatedBy, CreatedAtUtc DESC)` | "My requests" |
| `RequestHistory` | `(BusinessRequestId, OccurredAtUtc)` | Timeline |
| `StockMovements` | `(ProductId, WarehouseId, OccurredAtUtc DESC)` | Movement history |
| `StockMovements` | `(ReferenceType, ReferenceId)` | Trace by source document |
| `StockReservations` | `(ExpiresAtUtc)` filtered `Status = 'Active'` | Expiry background job |
| `StockReservations` | `(ReferenceType, ReferenceId)` | Find a request's reservations |
| `Incidents` | `(Status, Priority)` | Filtered list |
| `Incidents` | `(AssigneeId, Status)` | "My incidents" |
| `Incidents` | `(Status, ResolutionDueAtUtc)` and `(Status, ResponseDueAtUtc)` | Overdue queries and the SLA checker |
| `ApiUsageRecords` | `(ApiClientId, OccurredAtUtc DESC)` | Usage reports |
| `*.IdempotencyRecords` | `(ExpiresAtUtc)` | Cleanup job |

### Delete behavior and retention

- `DeleteBehavior.Restrict` on every FK. Nothing cascades.
- `ApiUsageRecords`: keep 90 days, then aggregate or purge (a future `ApiUsageDaily` rollup).
- `IdempotencyRecords`: purge after `ExpiresAtUtc`.
- History and ledger tables: kept indefinitely in v1.

---

## 12. EF Core implementation patterns

### 12.1 One DbContext per module

```csharp
public sealed class StockPilotDbContext(DbContextOptions<StockPilotDbContext> options) : DbContext(options)
{
    public const string Schema = "stockpilot";

    public DbSet<Product> Products => Set<Product>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<InventoryBalance> InventoryBalances => Set<InventoryBalance>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<StockReservation> StockReservations => Set<StockReservation>();
    public DbSet<StockTransfer> StockTransfers => Set<StockTransfer>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(
            typeof(StockPilotDbContext).Assembly,
            t => t.Namespace?.StartsWith("ForgeSuite.Modules.StockPilot") == true);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<decimal>().HavePrecision(18, 3);
        builder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(30);
    }
}
```

Registration, with a migrations history table per schema:

```csharp
services.AddDbContext<StockPilotDbContext>(options =>
    options.UseSqlServer(connectionString, sql =>
        sql.MigrationsHistoryTable("__EFMigrationsHistory", StockPilotDbContext.Schema)));
```

### 12.2 Entity configuration example: `InventoryBalance`

```csharp
public sealed class InventoryBalanceConfiguration : IEntityTypeConfiguration<InventoryBalance>
{
    public void Configure(EntityTypeBuilder<InventoryBalance> b)
    {
        b.ToTable("InventoryBalances", t =>
        {
            t.HasCheckConstraint("CK_InventoryBalances_OnHand", "[QuantityOnHand] >= 0");
            t.HasCheckConstraint("CK_InventoryBalances_Reserved",
                "[QuantityReserved] >= 0 AND [QuantityReserved] <= [QuantityOnHand]");
        });

        b.HasKey(x => x.Id);
        b.HasIndex(x => new { x.ProductId, x.WarehouseId }).IsUnique();
        b.Property(x => x.RowVersion).IsRowVersion();

        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
    }
}
```

### 12.3 Filtered unique index: idempotent escalation

```csharp
b.HasIndex(x => new { x.IncidentId, x.TargetType, x.Stage }).IsUnique();
```

The background service just inserts. A `DbUpdateException` from a unique violation means another check already escalated this stage, so it's safe to ignore.

### 12.4 Sequences for human-readable numbers

```csharp
modelBuilder.HasSequence<long>("RequestNumbers").StartsAt(1001);

b.Property(x => x.RequestNumber)
 .HasDefaultValueSql("NEXT VALUE FOR [flowforge].[RequestNumbers]")
 .ValueGeneratedOnAdd();
```

Format as `REQ-{RequestNumber}` in the response DTO, not in the database.

### 12.5 Cross-module references: ID only, no navigation

```csharp
// flowforge.RequestLine: a ProductId with no navigation property and no HasOne() call.
b.Property(x => x.ProductId).IsRequired();
b.HasIndex(x => x.ProductId);
```

Validate that the product exists through the StockPilot application contract (for example `IStockPilotCatalog.ProductExistsAsync`), never by querying `stockpilot` tables.

### 12.6 Master seed data (deterministic, delivered with migrations)

```csharp
b.HasData(
    new UnitOfMeasure { Id = 1, Code = "EA",  Name = "Each",     AllowsFractions = false, IsActive = true },
    new UnitOfMeasure { Id = 2, Code = "BOX", Name = "Box",      AllowsFractions = false, IsActive = true },
    new UnitOfMeasure { Id = 3, Code = "KG",  Name = "Kilogram", AllowsFractions = true,  IsActive = true });
```

Guid-keyed masters (Products, Warehouses) use hard-coded GUIDs in `HasData`. Demo transactional data (balances, requests) goes in a development-only seeder, not in migrations.

### 12.7 Audit columns interceptor

A `SaveChangesInterceptor` in BuildingBlocks sets `CreatedAtUtc`/`CreatedBy` on `Added` and `UpdatedAtUtc`/`UpdatedBy` on `Modified`. It gets the time from `TimeProvider` and the user from `ICurrentUser`. Register it on every module's DbContext.

---

## 13. Migrations per module

Each module is its own project (ADR-002), so migrations live in the module and the API is the startup project. Run from `backend/` with `$env:ASPNETCORE_ENVIRONMENT = "Development"`:

```powershell
# Pattern
dotnet ef migrations add <Name> --context <Module>DbContext --project src/Modules/<Module> --startup-project src/ForgeSuite.Api --output-dir Infrastructure/Persistence/Migrations
dotnet ef database update      --context <Module>DbContext --project src/Modules/<Module> --startup-project src/ForgeSuite.Api

# Already generated: FlowForge InitialCreate (flowforge.BusinessRequests, from the starter model)
dotnet ef database update --context FlowForgeDbContext --project src/Modules/FlowForge --startup-project src/ForgeSuite.Api
```

The `core` schema is owned by the `Core` module (ADR-001). Its first migration creates `core.AppUsers`:

```powershell
dotnet ef database update --context CoreDbContext --project src/Modules/Core --startup-project src/ForgeSuite.Api
```

## 14. Build order (aligned with the implementation plan)

| Phase | Schema | Tables |
|---|---|---|
| 0–1 | core | AppUsers, Departments, Positions, PositionAssignments (Roles and UserRoles deferred, see ADR-001) |
| 1 | flowforge | RequestTypes, BusinessRequests (extend the starter entity), RequestHistory |
| 2 | stockpilot | UnitsOfMeasure, ProductCategories, Products, Warehouses, AdjustmentReasons, InventoryBalances, StockMovements, StockTransfers, StockReservations, IdempotencyRecords |
| 3 | incidenthub | IncidentCategories, SlaPolicies, EscalationLevels, Incidents, IncidentStatusHistory, IncidentAssignmentHistory, IncidentComments, EscalationRecords |
| 4 | devgate | ApiScopes, RateLimitPolicies, SubscriptionPlans, ApiClients, ApiClientSubscriptions, ApiClientScopes, ApiCredentials, ApiUsageRecords, AdminAuditRecords |
| 5 | flowforge (+ optional outbox) | RequestLines, OutboxMessages if justified |

**Totals: 15 masters, 11 transactional, 7 ledger/history/audit, and 1 join table (`UserRoles`). That's 34 module tables across 5 schemas, plus 2 cross-functional table types (`IdempotencyRecords`, `OutboxMessages`) created in each schema that needs them, and 2 sequences.**
