# ADR-005: Idempotency-Key for stock commands

- **Status:** Accepted
- **Date:** 2026-11-01
- **Context slice:** Phase 2 · P2-3 (`feature/stockpilot-idempotency`); transfers (P2-4) and reservations (P2-5) use it as they arrive; FlowForge → StockPilot (Phase 5, ADR-008) passes the request id as the key
- **Relates to:** [ADR-015](ADR-015-inventory-ledger-guarded-updates.md) (the ledger whose writes this protects), [ADR-004](ADR-004-optimistic-concurrency.md) (edits use If-Match instead), [ADR-003](ADR-003-schema-per-module.md) (one table per module schema)

## Context

`POST` is not idempotent. When a stock receipt times out, or someone double-clicks, the client can't tell whether the first attempt was applied, so it retries, and the stock is counted twice. P2-2 left this gap open on purpose. The guarded updates of ADR-015 stop *overselling*, but they can't tell a retry from a second, genuine receipt.

The database design (§8) sketched an `IdempotencyRecords` table with an `InProgress`/`Completed` status and "InProgress older than the timeout: allow a retry". In that design the record and the command commit separately. A crash after the stock change commits but before the record is completed leaves an `InProgress` row, and the retry it then allows applies the change a second time: the very bug the table is meant to prevent.

## Decision

**Stock commands require an `Idempotency-Key` header, and the key's record commits in the same transaction as the command.** The design follows the IETF httpapi *Idempotency-Key* draft.

- **One transaction around the command** (`IdempotentAttribute<TContext>`, an MVC action filter in BuildingBlocks):
  1. Insert the key's row (`Scope`, `Key`, `RequestHash`).
  2. Run the action. Its writes go through the same module DbContext; the ledger joins the open transaction.
  3. Store the response (status, JSON body, `Location`).
  4. Commit.

  A crash anywhere rolls back both the change and the key, so a retry is always safe. A committed record always has its response, which is why the table has **no status column**.
- **A unique index on `(Scope, Key)` is the whole concurrency story.** A second request with the same key blocks on the first one's uncommitted row (SQL Server key lock). When the first commits, the second's insert fails (2601/2627), and it reads the stored row. If the first rolls back, the second's insert succeeds and it runs. Nothing polls, and no lock timeout has to be tuned.
- **Answers:**

  | Situation | Response |
  |---|---|
  | No key, or one that isn't 1–100 printable ASCII characters without spaces | `400 idempotency.key_required` / `idempotency.key_invalid` |
  | New key | the command runs; a 2xx response is stored |
  | Same key, same request | the stored status, body and `Location` are replayed, plus `Idempotent-Replayed: true` |
  | Same key, different request | `422 idempotency.key_reused` |
  | Same key while the first request is running | waits for it, then one of the two rows above |

- **Scope = the caller's user id + method + route template** (e.g. `…:POST api/inventory/receipts`). Two users, or two operations, never collide on a key.
- **"Same request"** means the same SHA-256 over the method, the path and the **bound arguments, re-serialised**. Whitespace and property order in the body don't matter.
- **Only successes are stored.** A failure (`409 stock.insufficient`, `404`, an exception) rolls back with everything else, so the key is free again: retrying after stock arrives works.
- **Retention: 24 hours** (`ExpiresAtUtc`). An expired row is deleted in the same transaction and the request runs as new. A purge job (`PurgeIdempotencyRecords`, every 15 minutes, batches of 1,000, [ADR-016](ADR-016-background-jobs-in-process.md)) deletes expired rows using the index on `ExpiresAtUtc`.
- **Applied to** `POST /api/inventory/receipts`, `/issues` and `/adjustments`. The OpenAPI document lists the header as required (an operation transformer reads the attribute), so the web client's types do too.

### Amendment 1 (2026-11-18): look first, insert second (ISSUE-101)
- The Docker stack's JSON logs (P7-1) showed an **Error with a stack trace on every ordinary retry**. EF Core logs a failed `SaveChanges` at Error before the filter catches the unique violation and replays. An expected outcome looked like a fault.
- The filter now **reads the key's row before inserting**. A retry after the first attempt committed (the usual case) is answered from that row: replay, or 422 for a different request. There's no failed insert and no Error.
- The unique index stays the guarantee for attempts that arrive **at the same moment**: both read nothing, one claims the key, and the other's insert waits and then fails as before. That rare race still logs one Error, which is acceptable for a genuine collision. Under READ COMMITTED the read also waits on an uncommitted claim, so it sees the committed result. Correctness doesn't depend on that.
- Cost: one indexed read per idempotent command. Proven by `IdempotencyTests.AnOrdinaryRetry_IsAnsweredWithoutAFailedInsert_SoNothingIsLoggedAsAnError` (log capture; fails on the old filter). The existing replay, 422, per-user scope and concurrent-claim tests are unchanged and green.

## Consequences

- Proven by `IdempotencyTests`. Among them, 20 parallel copies of one receipt (×3 rounds) give exactly one movement, one original response and 19 replays with the same movement id. **With the attribute removed, the same test fails (0 replays: 20 receipts).** Further tests cover a retry, a reused key (422), per-user and per-operation scope, a failure that isn't remembered, expiry, and a missing or malformed key.
- **Breaking for clients:** the three endpoints now refuse requests without a key. At the time only tests and `ForgeSuite.Api.http` called them.
- Locks are held a little longer. The balance row's lock now lasts until the whole command commits (including reading back the movement for the response), not just the ledger statement. That still takes milliseconds; the Gate 2 oversell test is unchanged and green.
- A replay returns the response **as it was** (e.g. the balance after the first receipt), not the current state. That's the point: the retrying client gets the answer it missed.
- **Known limitations:**
  - Numbers are compared as bound. `5` and `5.0` deserialise to decimals with different scales and so hash differently, which gives 422, not a replay. Clients retry with the bytes they sent first, so this doesn't happen in practice.
  - An action marked idempotent must return an object or status-code result. Anything else fails loudly (500, rolled back) rather than committing a response that can't be replayed.
  - The action's writes must use the same module DbContext. A write through another connection wouldn't be in the transaction.

## Alternatives considered

| Option | Why not |
|---|---|
| **Record and command committed separately** (`InProgress` → `Completed`, the DB design's first sketch; Stripe-style) | A crash between the two commits lets a retry apply the change again. Fixing that needs recovery logic; one transaction makes it impossible |
| **Answer an in-flight duplicate with `409 idempotency.in_progress`** (the IETF draft's suggestion) | Needs a lock timeout or `NOWAIT`, and the client has to retry again. Waiting for the first request, then replaying, gives the client its answer at once |
| **Store failures (4xx) too** | A retry after the cause is fixed (stock arrived) would keep replaying the old 409 until the key expired |
| **Deduplicate on the movement's `Reference`** | Optional free text with a business meaning; can't replay a response; doesn't cover adjustments without one |
| **Key store in Redis or a memory cache** | Can't commit atomically with the SQL change, and adds infrastructure for a single SQL Server deployment |
| **Middleware around the whole pipeline** | Would have to buffer the response stream and parse the raw body. The filter is opt-in per action and sees the bound arguments and the result object |
| **Make the key optional** | Clients that forget it silently lose the protection, and the double-count bug comes back |
