# ADR-015: Inventory ledger and concurrency: guarded atomic updates

- **Status:** Accepted, amended 2026-11-01 (P2-4: lock order for changes that touch two balances; P2-5: guarded reservation status)
- **Date:** 2026-10-31
- **Context slice:** Phase 2 · P2-2 (`feature/stockpilot-ledger`); used again by transfers (P2-4) and reservations (P2-5)
- **Relates to:** [ADR-004](ADR-004-optimistic-concurrency.md) (row versions and ETags for edits), [ADR-005](ADR-005-idempotency-key.md) (idempotency, P2-3: the ledger joins the key's transaction)

## Context

StockPilot must never let stock go below what's available, even when many requests change the same balance at once (Gate 2: "no oversell proven, every change audited"). Every balance change must also leave a ledger line.

The implementation plan's sequence diagram proposed **optimistic concurrency**: load the balance with its row version, check availability in code, save; on a version conflict, retry once or return 409. Under contention (a popular product, a busy warehouse) that turns into many conflicts: either users see random 409s for stock that *was* available, or the code retries in loops.

## Decision

**Each balance change is one SQL statement that checks and changes the row together, and returns the new values:**

```sql
UPDATE stockpilot.InventoryBalances
SET QuantityOnHand = QuantityOnHand + @delta, UpdatedAtUtc = @now
OUTPUT inserted.QuantityOnHand, inserted.QuantityReserved
WHERE ProductId = @productId AND WarehouseId = @warehouseId
  AND QuantityOnHand - QuantityReserved >= @quantity;   -- only for decreases
```

- **0 rows** on a decrease → `409 stock.insufficient` (with the amount available). No retry: the answer is final.
- **Increases** create the balance row on first use (`INSERT`). If two first receipts race, the unique index on (product, warehouse) rejects the second insert, which then retries the `UPDATE` once, inside the same transaction.
- **The ledger line** (`StockMovements`) is inserted in the **same transaction**, with the `OUTPUT` values as its `OnHandAfter`/`ReservedAfter` snapshot. A balance never changes without its line, and the line records exactly what the balance became.
- **Check constraints** (`QuantityOnHand >= 0`, `0 <= QuantityReserved <= QuantityOnHand`, movement `Quantity > 0`) are the last line of defence against bugs.
- **The ledger is append-only.** No code updates or deletes a movement; mistakes are corrected with an adjustment (a reason is required).
- **Balances have no row version.** Nobody edits a balance through a form: it only changes through these statements. Products and warehouses keep ETags for their edits (ADR-004).
- Implementation: [`StockLedger`](../../backend/src/Modules/StockPilot/Infrastructure/Persistence/StockLedger.cs) runs the statements as plain database commands inside EF Core's transaction, because EF's raw-SQL query API composes `SELECT`s and isn't meant for `UPDATE … OUTPUT`.

## Consequences

- Proven by `StockLedgerTests`: 50 parallel issues of 1 against 10 in stock → exactly 10 succeed, 40 get 409, the balance ends at 0, and the 10 snapshots are 9…0 (the updates applied one at a time). **With a naive read-check-write version swapped in, all 50 "succeeded"**: lost updates that the check constraint couldn't see, because each written value was non-negative.
- No retries, no row versions for balances, no long-held locks: the row lock lasts one statement plus the movement insert.
- The rule lives in SQL as well as C#. The domain still validates everything that doesn't depend on the current balance (positive quantity, unit, active product/warehouse, reason); only "is there enough?" is decided by the database.
- Reservations (P2-5) extend the same pattern (`QuantityReserved += @q WHERE available >= @q`), transfers (P2-4) run two guarded statements in one transaction.

## Alternatives considered

| Option | Why not |
|---|---|
| **Optimistic: row version + retry** (the plan's diagram) | Correct, but under contention most requests conflict and either fail or retry; the retry logic is easy to get subtly wrong |
| **Pessimistic: `SELECT … WITH (UPDLOCK)` then `UPDATE`** | Also correct; holds the lock across a round trip, and every code path must remember the hint (see SQL L3-03) |
| **Application lock per product** (as for org re-parenting, ADR-009) | Serialises *all* changes to a product, even in different warehouses; unnecessary when one row is the whole decision |
| **Event-sourced balances** (balance = sum of movements, computed) | No separate balance row to keep in step, but "is there enough?" then needs a consistent read of the sum, which brings back the concurrency problem plus slower reads |

## Amendment 2026-11-01 (P2-4 transfers): a fixed lock order for multi-row changes

**Context.** A transfer changes two balance rows in one transaction: a guarded decrease at the source and an increase at the destination. Done in source-then-destination order, a transfer A→B locks A and waits for B while a transfer B→A locks B and waits for A. SQL Server detects the cycle and kills one of them (error **1205**, deadlock victim), which reaches the user as a 500.

**Decision.** Any change that touches more than one balance row changes them **in warehouse-id order** (`Guid.CompareTo`), whatever the direction. When the destination sorts first, its increase runs first; if the source's guarded decrease then finds too little, the `409 stock.insufficient` exception rolls the increase back with the rest of the transaction. Any consistent total order works, because every transaction computes the same one. Reservations that touch several rows (P2-5) follow the same rule.

**Consequences.**
- Proven by `StockTransferTests.OppositeTransfers_AtTheSameTime_DontDeadlock_AndTheTotalStays`: 40 simultaneous transfers (20 each way) ×3 rounds all succeed and both balances end where they started. **With source-first order swapped in, the same test failed in 3 of 3 runs, with SQL Server error 1205 in the log.**
- `StockTransferTests.TheDestinationFirstInLockOrder_StillRollsBack_WhenTheSourceFallsShort` covers the rollback path in both directions.
- A transfer still holds its two row locks for milliseconds; the idempotency key's row (ADR-005) is always locked first, so it can't join a cycle.

| Alternative | Why not |
|---|---|
| Catch 1205 and retry | Treats the symptom: the work is wasted and redone, and the retry must happen inside the idempotency transaction |
| Application lock per product (`sp_getapplock`) | Serialises every transfer of the product, even between unrelated warehouses |
| One `MERGE` for both rows | Hard to read, MERGE has a history of concurrency bugs, and it still needs the guard |

## Amendment 2026-11-01 (P2-5 reservations): guarded status transitions

**Context.** A reservation ends exactly once: Released, Consumed or Expired. Release and consume come from people, expiry from a background job (P2-5b), and two of them can arrive at the same moment. The DB design sketched a row version with If-Match for this.

**Decision.**
- **The status change is itself a guarded statement:** `UPDATE StockReservations SET Status = @outcome, ClosedAtUtc = @now, ClosedById = @actor OUTPUT … WHERE Id = @id AND Status = 'Active'` (consume adds "not past its expiry", expire adds "past its expiry"). The winner gets the row back and changes the balance in the same transaction. A loser gets no row, and one read says why: `404 reservation.not_found`, `409 reservation.not_active` (already ended), `409 reservation.expired` (consume too late) or `409 reservation.not_due` (expire too early).
- **Reserved quantity uses the same balance guards:** reserving takes from *available* (`OnHand - Reserved >= q`, like an issue, `409 stock.insufficient`); release, consume and expire take from *reserved* (`Reserved >= q`, there by construction; failing it is a bug and throws).
- **Lock order:** closing locks the reservation row, then its balance; reserving locks the balance, then inserts the new reservation. Each touches one balance, so reservations can't deadlock with each other or with transfers.
- No row version on reservations, and actions don't take If-Match: the guard makes a lost race a clear 409, not a 412 about an ETag the client never needed.

**Consequences.**
- Proven by `StockReservationTests.ReleaseAndConsume_AtTheSameMoment_ExactlyOneWins`: 10 reservations, each released and consumed at once. Exactly one of each pair succeeds, and the balance ends with nothing reserved and on hand reduced by exactly the number consumed. **With `AND Status = 'Active'` removed, the same test and the "release twice" test failed: the second close was no longer refused, and the reserved-quantity safety net threw 500s.**
- `FiftyParallelReservations_AgainstTenAvailable_ExactlyTenHold` and `IssuesAndReservations_Racing…` show reserving can't oversell, alone or mixed with issues.
