# ADR-008: An approved stock request reserves stock (cross-module scenario)

- **Status:** Accepted; amended 2026-11-11 (P5-2: decisions on one request are serialised, see the amendment below)
- **Date:** 2026-11-10
- **Context slice:** Phase 5 · P5-1 (`feature/flowforge-request-lines`): request lines; P5-2 (`feature/stock-reservation-on-approval`): approval reserves; P5-3 (`feature/shortage-opens-incident`): a shortage opens an incident. Phase 5 complete.
- **Relates to:** [ADR-002](ADR-002-module-layout.md) (contracts between modules), [ADR-003](ADR-003-schema-per-module.md) (a schema and DbContext per module), [ADR-005](ADR-005-idempotency-key.md) (idempotency), [ADR-010](ADR-010-configurable-approval-flows.md) (steps), [ADR-015](ADR-015-inventory-ledger-guarded-updates.md) (guarded reservations), [ADR-017](ADR-017-incident-lifecycle-and-sla.md) (incidents)

## Context

The first business flow that crosses three modules ([Implementation Plan §6](../ForgeSuite_Implementation_Plan.md)): a **stock request** (FlowForge request type `STOCK`, `RequiresStock = true`) lists the products it needs. When the last approval step approves it, StockPilot must hold that stock. If there isn't enough, the approver is told (409), the request stays pending, and IncidentHub records an Inventory incident.

Each module owns its schema and DbContext (ADR-003) and never touches another module's tables. So FlowForge's approval and StockPilot's reservation are saved in **two transactions**, on two connections. Whatever we choose has to say what happens between them.

## Decision

1. **Reserve first, then save the approval; idempotent per request; no inline undo.** On the final approval, FlowForge calls StockPilot's `IStockReservations` contract with the request id as the source reference. StockPilot holds every line, or none, in one transaction; a unique index on the reservation's source makes a repeat return the existing holds instead of holding twice. Then FlowForge saves `Approved` with the reservation ids on its lines.
   - **Crash between the two:** the request is still pending, with an early hold. The next approve reuses the holds (idempotent); a reject releases them (`ReleaseForSource`, also idempotent).
   - **Two approvers racing** (a shared position): both reserve the *same* holds; one save wins, the other gets 409 `concurrency.conflict`. Undoing on a failed save would release the winner's stock, so there is no inline undo. *(Amended 2026-11-11: decisions on one request now run one at a time, see below; the unique index still guards callers of the contract that don't hold that lock.)*
2. **All or nothing across lines**, in one StockPilot transaction. Balance rows are locked in a fixed (warehouse, product) order, so two multi-line requests can't deadlock (the transfer rule of ADR-015, generalised).
3. **Reserve at the final approval only**, not at submit: stock isn't held while a request waits.
4. **Request lines** (P5-1): product, warehouse and quantity per line; only on request types that need stock; at least one to submit; at most 20; one line per (product, warehouse). Checked against StockPilot's catalog through the read contract `IInventoryCatalog` when the draft is saved (400) and again at submit (409, the catalog may have changed). Updating a draft replaces all its lines.
5. **No expiry on a request's reservations:** the stock is held until a warehouse operator consumes or releases it (the existing reservation endpoints).
6. **A shortage opens one incident per request** (P5-3): category `INV`, reported by the approver, priority from the request (Urgent and High → P2, Normal → P3, Low → P4). A repeated failure adds a comment to the open incident instead of opening another.
7. **The incident is best effort:** if it can't be created, the failure is logged and the approver still gets the shortage 409; their retry tries the incident again.
8. **API only in Phase 5.** The request screens, with lines and the shortage message, are Phase 6. No new external (DevGate) routes.

**Contracts** live in `ForgeSuite.Contracts` (ADR-002), implemented by the owning module and called only through the interface: `Inventory/IInventoryCatalog` (P5-1), `Inventory/IStockReservations` (P5-2), `Incidents/IIncidentReporter` (P5-3).

## Amendment 2026-11-11 (P5-2): one decision at a time per request

Building P5-2 showed a race that decision 1 didn't cover. Two holders of the approver position decide the same stock request at the same moment, A approves and B rejects. If A reserves and saves first, B (which loaded the request while it was still pending) releases the holds and only then fails its own save with 409. The request is Approved with nothing held, and no later action repairs it. The row version catches B's save, but too late: B's release in StockPilot has already happened.

**Decision:** approve and reject run in a FlowForge transaction that first takes an **update lock on the request's row** (`SELECT … WITH (UPDLOCK, ROWLOCK)`) and holds it until the decision is saved. B waits for A, then sees the request is no longer pending (409 `request.not_pending`) before touching StockPilot. Locks are always taken in the same order, the FlowForge row first, then StockPilot's rows on StockPilot's own connection, and StockPilot never waits on FlowForge, so this adds no deadlock. Readers aren't blocked (update locks are compatible with shared locks).

Red-proved: without the lock, `ApproveAndRejectAtOnce_NeverLeaveAnApprovedRequestWithoutItsStock` fails (an approved request with no hold), and two approvers at once get `concurrency.conflict` instead of `request.not_pending`.

**Also built in P5-2:**
- `IStockReservations` (results, not exceptions), implemented in StockPilot (`ReservationsForOtherModules`). The approver is the actor; there's no role check inside the contract, because the approval is the authority.
- `StockReservations.SourceType/SourceId/SourceLine` (migration `AddReservationSource`) with `UX_StockReservations_ActiveSource`, unique among **active** holds only, so a hold released by an operator doesn't block a later approval.
- `IStockLedger.ReserveAllAsync`: one transaction, balance rows in (warehouse, product) order, the order transfers already use for their two rows.
- 409 `request.stock_unavailable` with `shortages` (line, product, SKU, warehouse, requested, available, `short` or `unavailable`), through optional `Extensions` on domain exceptions (BuildingBlocks).
- The reservation list filters by `sourceId`; reservation responses show the source.

**Known rare case:** an operator releasing a request's early hold at the very moment an approval retry re-reserves the same line can deadlock in SQL Server (the release holds the reservation row and waits for the balance; the reserve holds the balance and waits on the unique index entry). SQL Server picks a victim (error 1205) and that call fails; a retry succeeds. Accepted: it needs a crash *and* an operator acting on that request within milliseconds.

## Built in P5-3 (2026-11-11): a shortage opens one incident per request

- `ForgeSuite.Contracts/Incidents/IIncidentReporter`, implemented in IncidentHub (`IncidentsForOtherModules`): **report or add to** the incident about a source. It returns the incident's id and number and whether it was new (a result, not an exception).
- **Open means "not Closed"** (P5-3 decision 1a): a repeat while the incident is New, Assigned, InProgress or even Resolved adds a comment to it; after Closed, the next shortage opens a new incident. `UX_Incidents_OpenSource` (unique on `SourceModule, SourceReference` where `Status <> 'Closed'`) makes two reports at once end up as one incident and comments. It reuses the `SourceModule`/`SourceReference` columns ADR-017 had left for Phase 5 (migration `AddIncidentSource` adds only `CK_Incidents_Source` and the index).
- The **approver reports and comments** (decision 2a): they can see the incident; other approvers' comments are recorded but visibility stays as ADR-017 says (decision 5a). Category `INV`; priority Urgent/High → P2, Normal → P3, Low → P4, unchanged on repeats (decision 3a); the usual SLA policies and escalation apply.
- The 409 `request.stock_unavailable` carries `incident: { id, number, created }` and says "Reported as INC-n" (decision 4a); `incident` is null when IncidentHub couldn't take it. That failure is logged as an error with the request id, and the approver still gets the shortage (decision 7a).
- End to end: `CrossModule/StockRequestStoryTests` and `ForgeSuite.Api.http` steps 90–99.

**Phase 5 is complete:** an approved stock request reserves stock across modules, shortages become incidents, no table is written by another module, and no outbox was needed (the plan's step X5). DevGate already protects the external StockPilot route (P4-2, X4).

## Consequences

- No new infrastructure: no outbox, no shared transaction, no message broker.
- A request can sit in `PendingApproval` with stock already held, after a crash between the reserve and the save. It's visible (the reservation's source names the request) and the request's next decision settles it. A request that is never decided keeps its hold: accepted, and a candidate for a reconciliation job if it's ever seen.
- ADR-005's sentence "FlowForge → StockPilot passes the request id as the key" is implemented as a **source reference with a unique index**, not as an `IdempotencyRecords` row: there is no HTTP response to replay in-process.
- Each request-line check is a call into StockPilot at save and submit; a few rows, one query.

## Alternatives considered

| Option | Why not |
|---|---|
| One transaction across both DbContexts (shared connection or `TransactionScope`) | Atomic, but every module would share one connection and database for its writes, which closes the path to extracting a module (ADR-003) |
| Outbox: save `Approved`, reserve in the background | The approver can't get the shortage 409 the scenario asks for; a request would be approved and then turn out to lack stock; a dispatcher, retries and a new status to build |
| Undo (release) when FlowForge's save fails | Releases the winner's stock when two approvers race; still leaves a crash window |
| Reserve at submit | Holds stock for requests that may be rejected, for as long as approval takes |
| Reserve each line separately | Partial holds: half a request's stock is held while the rest is short |
