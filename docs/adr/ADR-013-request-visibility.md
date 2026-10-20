# ADR-013: Request visibility (object-level authorization)

- **Status:** Accepted
- **Date:** 2026-10-20
- **Closes:** ISSUE-013 (any signed-in user could read every request: OWASP API #1, BOLA)
- **Amends:** [ADR-001](ADR-001-identity-and-roles.md) (a third layer after authentication and account status)

## Context

After Slice A, reading requests needed *a* valid token; after Slice U2, an *Active* account. Neither says **which** requests someone may see. `GET /api/requests`, `GET /{id}` and `GET /{id}/history` returned everything to everyone: titles, amounts, and other people's rejection comments.

The user deferred this on 2026-10-19 until "before the frontend shows request lists". U4 is that frontend. The rule was agreed for the UI phase (2026-10-20): your own requests, plus those routed through a position you hold (or held); Admins see all; others get 404.

The user's choices for Slice U3:
- **1a:** "held" means steps you decided, not every position you ever held.
- **2a:** commands answer 404 for invisible requests too.
- **3a:** add a "my requests" filter now.

## Decision

### The rule

A request is visible to the caller if **any** of these holds:

| # | Condition | Notes |
|---|---|---|
| 1 | `CreatedBy` = the caller | Drafts have no steps, so only their creator sees them |
| 2 | Any of its steps is routed to a position the caller **holds now** | Any step status: waiting, pending, decided, skipped. A successor in the position sees that desk's past requests |
| 3 | The caller **decided** one of its steps (`DecidedBy`) | Keeps what you acted on visible after you move positions (decision 1a) |
| 4 | The caller's token has `Admin` | Seeing isn't deciding: Admins still can't approve without the step's position |

Everyone else gets **`404 request.not_found`**, the same answer, with the same body shape, as for an id that doesn't exist.

### Where it is enforced

- **One rule, one place:** `RequestVisibility.VisibleTo(RequestViewer)`, an `IQueryable<BusinessRequest>` filter in FlowForge's Application layer. `CurrentRequestViewer` (scoped) builds the viewer once per HTTP request: user id, current positions (`IOrganizationDirectory`), and Admin from the token.
- **In the query, not after loading.** The filter becomes `WHERE CreatedBy = @me OR EXISTS (step routed to my positions OR decided by me)`, so lists, counts and pages only ever contain visible rows.
- **Reads:** list, get, history and awaiting-my-approval start from it.
- **Commands (decision 2a):** `IBusinessRequestStore.FindVisibleAsync` is the store's only lookup. Edit, submit, approve and reject on an invisible request answer 404 before any other rule. A request you *can* see but may not act on keeps its 403 (`request.not_creator`, `request.self_approval`, `request.not_approver`).
- **"My requests" (decision 3a):** `GET /api/requests?createdByMe=true`.
- **Index:** filtered `IX_RequestApprovalSteps_DecidedBy` (`WHERE DecidedBy IS NOT NULL`) for rule 3. `CreatedBy` and `(ApproverPositionId, Status)` were already indexed. Migration `AddStepDecidedByIndex`.

## Consequences

- **Breaking for API callers (none yet):** lists shrink to what you may see; hidden requests answer 404 everywhere.
- **Moving jobs changes what you see.** You lose the old desk's requests you didn't decide, and gain the new desk's.
- **Approval history stays visible to deciders forever.** That's intended: you can always explain your own decisions.
- **No department-wide visibility** (e.g. a Head of IT seeing every IT request). Heads see what's routed to them. Add a rule here if that's ever needed.
- **ETag/If-Match behaviour (ADR-004) is unchanged** for visible requests.

## Alternatives considered

- **EF Core global query filter on `BusinessRequest`:** it applies automatically, but it needs the viewer while the DbContext is being created (an async positions lookup). It would also silently filter seeders, migrations' data checks and future background jobs, which then need `IgnoreQueryFilters()`. Rejected: an explicit filter is visible at each use and tested per endpoint.
- **Check after loading** (load the request, then `if (!CanSee) return 404`): fine for one object, wrong for lists (pages and counts include hidden rows, or pages come back short). Rejected.
- **403 for invisible requests:** tells an attacker the id exists (an existence oracle). Rejected.
- **"Every position you ever held" for rule 3 (option 1b):** a person who moved on would keep seeing the old desk's *future* requests. Rejected.
- **Department-scoped visibility:** needs a rule for who counts as "in" a department across the tree. Deferred until there's a need.
