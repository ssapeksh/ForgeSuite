# Gate 2 · StockPilot (Phase 2)

> **Question:** no oversell proven, every change audited? ([Implementation Plan](../ForgeSuite_Implementation_Plan.md), Phase 2)
> **Reviewed:** 2026-11-03, on `main` at `85f48cf` (P2-0 … P2-6b), then closed on `feature/gate-2-closeout`.
> **Verdict:** **passed** (2026-11-06): CI green on `a7473c6`, which contains the close-out commit `0e5d350` and everything after it.

## 1. What Phase 2 had to deliver

| Plan step | Delivered in | Status |
|---|---|---|
| S1 Product and Warehouse, active flag, reorder threshold | P2-1 | ✅ |
| S2 InventoryBalance + StockMovement ledger | P2-2 ([ADR-015](../adr/ADR-015-inventory-ledger-guarded-updates.md): guarded single-statement updates instead of a row version) | ✅ |
| S3 Receipts, issues, adjustments (with a reason) | P2-2 | ✅ |
| S4 Transfers: one transaction, source ≠ destination | P2-4 (check constraint, warehouse-id lock order) | ✅ |
| S5 Reservations: reserve, release, consume, expiry job | P2-5a, P2-5b ([ADR-016](../adr/ADR-016-background-jobs-in-process.md)) | ✅ |
| S6 Idempotency-Key: store and replay the response | P2-3 ([ADR-005](../adr/ADR-005-idempotency-key.md)) | ✅ |
| S7 Concurrency: parallel oversell test on real SQL Server | P2-2 … P2-5 | ✅ |
| S8 Low-stock report, movement history | P2-2 | ✅ |
| Web screens (pulled forward from Phase 6) | P2-6a, P2-6b | ✅ |

All five StockPilot acceptance criteria in the [Project Scope](../ForgeSuite_Project_Scope.md) §5 are met.

## 2. No oversell: the evidence

All of these run against a real SQL Server: LocalDB on a developer machine, a SQL Server 2022 container in CI.

| Test | What it proves |
|---|---|
| `StockLedgerTests.FiftyParallelIssues_AgainstTenInStock_ExactlyTenSucceed_NeverNegative` (3 rounds) | 50 issues at once against 10: exactly 10 × 201, 40 × 409, balance 0, the ten "after" snapshots are 9 … 0 |
| `StockReservationTests.FiftyParallelReservations_AgainstTenAvailable_ExactlyTenHold` | The same for reservations (available = on hand − reserved) |
| `StockTransferTests.FiftyParallelTransfers_AgainstTenAvailable_ExactlyTenHappen_AndNothingIsLost` | The same for transfers, plus the total across warehouses never changes; opposite transfers don't deadlock |
| `StockLedgerTests.ParallelFirstReceipts_MakeOneBalance_WithEveryUnitCounted` | The first-receipt insert race creates one balance row and loses no unit |
| `IdempotencyTests.TwentyParallelCopies_OfOneRequest_MoveStockOnce_AndAllGetTheSameAnswer` | A retried command moves stock once |
| `BackgroundJobTests` (two jobs at once; job vs. people releasing) | Every reservation ends exactly once |
| **`LedgerInvariantTests.AfterAMixedParallelWorkload_EveryBalance_ReconcilesWithItsLedger`** (new at this gate) | After 120 mixed commands at once, then every reservation ended by release, consume or the expiry job while more issues and transfers compete: **every balance in the database** equals the signed sum of its ledger, its newest snapshot and its active reservations; every transfer has exactly its two halves; every reservation has exactly its movements |

Behind the code, the database refuses what must never happen: `CK_InventoryBalances_OnHand` (≥ 0), `CK_InventoryBalances_Reserved` (0 ≤ reserved ≤ on hand), `CK_StockMovements_*`, `CK_StockTransfers_Warehouses`, `CK_StockReservations_*`.

## 3. Every change audited

| Change | Where it is recorded | Who / when |
|---|---|---|
| Any stock change (receipt, issue, adjustment + reason, transfer half, reserve, release, consume, expire) | `StockMovements`: append-only, written in the same transaction as the balance, with the balance after | `ActorId`, `OccurredAtUtc` |
| Transfer | `StockTransfers` + its two movements | `ActorId`, `OccurredAtUtc` |
| Reservation lifecycle | `StockReservations` (status, closed at/by) + its movements | `ActorId`, `ClosedById` |
| Product / warehouse create, edit, (de)activate | **Gap found at this review, closed:** `CreatedBy`/`UpdatedBy` columns filled by the new `AuditingInterceptor` (`IAuditable`, BuildingBlocks); test `CatalogTests.Audit_RecordsWhoCreated_AndWhoChangedLast` | last change only (by design: the catalog has no history requirement; the stock ledger is the history) |
| Reference data | Seeded by migrations, read-only through the API | n/a |

Rows created before the audit columns existed show `00000000-0000-0000-0000-000000000000` (`AuditActor.System`, honestly "unknown").

## 4. Quality gate checklist (§9)

| Item | Result | Notes |
|---|---|---|
| Business rules documented and enforced | ✅ | ADR-005/015/016, DB design §2, backend README; domain + guarded SQL |
| Validation returns consistent ProblemDetails | ✅ | `code` on every domain error; validation 400 as `ValidationProblemDetails` |
| Status codes correct | ✅ | 200/201/400/401/403/404/409/412/422/428 as designed; 429 belongs to Phase 4 |
| Transactions and concurrency verified on real SQL Server | ✅ | §2 above |
| Unit tests cover the invariants | ✅ | `StockPilot.UnitTests` (69) |
| Integration tests cover API and database paths | ✅ | `ForgeSuite.IntegrationTests/StockPilot` |
| Authorization enforced on the server | ✅ | Active-user gate on everything; `InventoryOperator` for stock commands; `InventoryOperator`/`Admin` for catalog changes and history |
| Logs structured, no secrets | ✅ | Message templates only; nothing logs bodies, tokens or keys |
| OpenAPI and README updated | ✅ | **Gap found, closed:** 401 was documented on 1 of 73 operations, 403 on 9. An operation transformer (`AuthResponsesDocumentation`) now adds them everywhere they apply; test `OpenApiDocumentTests.ProtectedOperations_DescribeUnauthorizedAndForbidden` |
| CI is green | ✅ | GitHub Actions green on `a7473c6` (2026-11-06; both jobs), which includes the close-out commit. The frontend job had been red since U4 (ISSUE-040), fixed in `ef19fe8` |

## 5. Accepted limitations (carried forward)

- Transfers are instant: no "in transit" stock (P2-4 decision 1a).
- Expired reservations are freed up to one job interval (1 min) late (ADR-016).
- Idempotency fingerprints treat `5` and `5.0` as different requests (ADR-005).
- Catalog audit keeps the last change only; core org entities have neither audit columns nor row versions yet (ADR-004 known gap).
- Background jobs are in-process with no leader election; guarded writes make duplicates harmless (ADR-016).

## 6. Next

Phase 3 (IncidentHub), then Phase 4 (DevGate), back to back. IncidentHub reuses the periodic-job host (ADR-016) and the auditing interceptor.
