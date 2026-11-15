# ADR-004: Optimistic concurrency with RowVersion, ETag and If-Match

- **Status:** Accepted
- **Date:** 2026-10-20

## Context

Two concurrency failures were possible in FlowForge before this decision:

1. **A race.** Two holders of a shared position, Bob and Carol, decide the same request in the same few milliseconds: Bob approves, Carol rejects. Both requests load the request while it is Pending, both pass the state machine, and both save, so the last write wins. Bob is told 200 "Approved" while the stored request ends up Rejected, with `DecidedBy` overwritten. Two admins saving the same approval flow at once hit the unique (`Key`, `Version`) index, and the second got a 500.
2. **A stale read (lost update).** Admin A is looking at flow version 2 when admin B saves version 3. A's edit, built on version 2, becomes version 4 and silently drops B's change. The same happens when a creator edits one draft in two browser tabs.

The Engineering Approach (gap #5) and the DB design ("every contested row has a `RowVersion`") required a fix in Phase 1. The documents said "a mismatch returns 409". RFC 9110 defines **412 Precondition Failed** for a failed `If-Match`, and **428 Precondition Required** when a server requires a condition the client didn't send.

## Decision

### Detecting races: `rowversion` on aggregate roots
- `BusinessRequests`, `ApprovalFlows` and `ApprovalFlowRules` get a SQL Server **`rowversion`** column. It's mapped as an EF Core **shadow property** (`HasRowVersion()` in BuildingBlocks), so domain classes don't carry a persistence detail.
- EF adds `WHERE RowVersion = @original` to every UPDATE. A stale write updates zero rows, and `SaveChanges` throws `DbUpdateConcurrencyException`.
- **One version per aggregate.** Steps live in `RequestApprovalSteps`, but every change to a request also updates its root row (`UpdatedAtUtc`), so the root's version protects the step changes too. Creating flow version N+1 updates row N (`IsCurrent = 0`), so two admins racing can't both succeed.

### Detecting stale reads: `ETag` and `If-Match`
- Every single-resource response (GET and the result of a change) has `ETag: "<base64 rowversion>"`. It's a strong tag. DTOs carry the same value as `eTag`, so list screens have it per row.
- Clients send it back in `If-Match`. The server compares it with the version it just loaded **before doing anything else**. Parsing follows RFC 9110: `*` matches any version, a list matches if any tag matches, and weak tags never match. One leniency: a single unquoted tag is accepted, because people copy the value without its quotes.
- **Where `If-Match` is required:**
  - **Edits** (`PUT /api/requests/{id}`, `PUT /api/approval-flows/{key}`, `PUT /api/approval-flow-rules/{id}`): required. Without it the response is 428. This is where lost updates happen.
  - **Actions** (submit, approve, reject, deactivate): optional, but checked when sent. The state machine already refuses a request that is no longer pending, and the rowversion catches true races.
- CORS exposes the `ETag` header (`WithExposedHeaders("ETag")`). Without that, browser code can't read it.

### Status codes (ProblemDetails with a `code`)
| Situation | Status | `code` |
|---|---|---|
| `If-Match` sent but stale | **412** | `concurrency.stale` |
| `If-Match` missing where required | **428** | `concurrency.if_match_required` |
| Malformed `If-Match` | 400 | `concurrency.if_match_invalid` |
| A race caught at `SaveChanges` (`DbUpdateConcurrencyException`) | **409** | `concurrency.conflict` |
| A race caught by a unique index (SQL errors 2601/2627) | **409** | `conflict.duplicate` |

`DomainExceptionHandler` maps 412 and 428 (new `DomainPreconditionFailed/RequiredException`). A new `PersistenceExceptionHandler` maps the two save-time races, so the database's guards no longer surface as 500s.

### Verification
On real SQL Server (LocalDB): fixed-order tests (two tabs, stale flow edit, two DbContexts) and **repeated real races** (approve vs reject, 15 rounds; two parallel flow `PUT`s, 8 rounds). Each round has exactly one winner, and the stored state is the winner's. Test output shows how many rounds actually collided at save (14 of 15 on the first run).

## Consequences

- **Breaking for clients:** the three `PUT` endpoints need `If-Match`, so a client must GET (or keep the previous response) before editing. The `.http` file shows the pattern.
- Losers of a race get a clear "reload and try again" instead of a silent overwrite or a 500.
- No locks are held between reads and writes. Throughput is unaffected; conflicts cost one retry for the loser.
- **Write skew across rows (was not covered).** Two admins can each re-parent a different position (X under Y, Y under X) at the same moment. Each passes its own cycle check, and together they form a loop. Row versions can't see it, because different rows change. **Fixed 2026-10-31 (ISSUE-024):** re-parenting is serialised with an application lock (ADR-009 amendment). The general lesson stands: row versions guard the row you write, not the rows you read.
- Core organisation entities had no row version, so their admin edits were last-write-wins. **Closed in P6-4b (amendment 2 below)** for departments and positions; assignments deliberately have none (ADR-009 amendment, P6-4a).

## Alternatives considered

- **409 for a stale `If-Match`** (what the earlier documents said). Rejected: RFC 9110 defines 412, and keeping "stale precondition" separate from "conflict at save" tells clients which situation they are in. The documents were corrected.
- **Pessimistic locking** (`SELECT … WITH (UPDLOCK)` or holding a transaction while the user decides). It blocks other users and holds locks across user think-time. Optimistic concurrency fits a system where conflicts are rare.
- **`If-Match` required everywhere.** Strictest, but every approve click would need a fresh read, even though the state machine and the rowversion already make it safe.
- **`If-Match` optional everywhere** (as Azure does). Clients that leave it out still lose updates on edits.
- **A `Version` int maintained by the application** instead of `rowversion`. It works on any database, but has to be incremented by hand on every change and is easy to forget. `rowversion` is maintained by SQL Server.
- **Timestamps (`UpdatedAtUtc`) as the concurrency token.** Clock resolution and clock skew make it unreliable.

## Amendment 1 (2026-10-20): `AppUser` uses a status counter, [ADR-012](ADR-012-user-account-lifecycle.md)

The rejected alternative above, "a `Version` int maintained by the application", is used for **one table**, `core.AppUsers`. Its rowversion would change on every `LastSeenAtUtc` write that a user's own sign-in makes. An admin approving or deactivating that user would then get a false `412`, though nothing they decide on had changed.

`AppUser.StatusVersion` goes up by one only on a status change, and is the EF concurrency token. The ETag is `"v{n}"`. The "easy to forget" risk stays small: one private method (`ChangeStatus`) is the only place that increments it, and unit tests check that it does. Everything else in this ADR (412 / 428 / 409, optional If-Match on actions) applies unchanged.

## Amendment 2 (2026-11-15): departments and positions, P6-4b

- **Decision (P6-4 plan, 6a):** `core.Departments` and `core.Positions` get a `RowVersion` (migration `AddOrgRowVersionsAndAuditColumns`), and every read and command answer carries the ETag (lists too, so a screen can edit straight from a list).
- **Same rules as the other modules:** `PUT /api/org/departments/{id}` and `PUT /api/org/positions/{id}` **require** `If-Match` (428 `concurrency.if_match_required` without, 412 `concurrency.stale` when it doesn't match). Deactivate and the new reactivate endpoints check it when sent. A change that lands between the check and the save still loses on the rowversion (409 `concurrency.conflict`).
- **Breaking:** clients that PUT without `If-Match` now get 428. Only tests did (8 calls, updated); the web app's Organisation screen always sends it.
- **Unchanged:** the re-parenting lock (ISSUE-024, ADR-009) still serialises moves. Row versions guard the row you write; the lock guards the chain you read.
- **Assignments have no row version** on purpose: their commands are one-way and guarded by filtered unique indexes (ADR-009 amendment, P6-4a).
