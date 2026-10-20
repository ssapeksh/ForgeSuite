# ADR-012: User account lifecycle and the active-user gate

- **Status:** Accepted
- **Date:** 2026-10-20
- **Amends:** [ADR-001](ADR-001-identity-and-roles.md) (who may use the API), [ADR-004](ADR-004-optimistic-concurrency.md) (a counter instead of a rowversion for one table)

## Context

Since ADR-011, anyone can register in Keycloak. Keycloak gives every new account the `Requester` role and makes them verify their email. On their first API call, Core used to create an `AppUser` with `IsActive = true`, and nothing ever checked that flag. So **a stranger who registered could create requests straight away**.

The user decided (2026-10-20) on **self-registration with admin approval**. A token proves *who* someone is; it doesn't prove an admin let them in. The API needs a rule of its own.

The user's choices for Slice U2: store the last status change (who, when, why) (1a); optionally assign a position as part of approving (2a); tests run the real policy (3a).

## Decision

### The lifecycle

`AppUser.Status` replaces `IsActive`:

```
            approve                     deactivate
 Pending ───────────► Active ◄──────────────────► Deactivated
    │                   ▲          reactivate
    │ reject            │ approve
    ▼                   │
 Rejected ──────────────┘
```

| How the account is created | Starts |
|---|---|
| First API call (just-in-time), ordinary token | **Pending** |
| First API call, token carries `Admin` | **Active**: someone has to approve the first users, and the identity provider already vouches for admins |
| Pre-provisioned by an admin (`POST /api/users`) or by the demo seeder | **Active**: an admin created it |
| Existing rows, migration `AddUserLifecycle` | `IsActive = 1` → Active, otherwise Deactivated |

Rules, in the domain (`AppUser`):
- **No self-service status changes:** `403 user.self_action`. This stops an admin locking out themselves, possibly the last admin.
- **A transition not allowed from the current status** → `409 user.invalid_transition`.
- **Reject and deactivate need a reason** (`400 user.reason_required`, up to 500 characters). It's stored with `StatusChangedBy` and `StatusChangedAtUtc`. Approve and reactivate clear it.
- **Approve takes an optional `positionId`.** The assignment is saved together with the status change, so an account is never Active without the position the admin meant to give it. If the position is invalid, the account stays Pending.

### The gate: policy-based authorization

- `ActiveUserRequirement` (BuildingBlocks) is decided by `ActiveUserHandler` (Core, which owns accounts). It succeeds only for an **Active** account, so any other or unknown status fails: the gate **fails closed**.
- **Where it applies:** to every controller endpoint by convention, `app.MapControllers().RequireAuthorization(Policies.ActiveUser)`. It is also the default and fallback policy, for anything mapped another way.
  - It can't simply be the default policy: in ASP.NET Core, `[Authorize(Roles = "Admin")]` *replaces* the default policy instead of adding to it, so every admin endpoint would bypass the gate.
- **Exemption:** `[AllowInactiveUser]` lets a not-yet-active user call an endpoint. Only `GET /api/users/me` has it, so a client can show "awaiting approval". An integration test checks that every controller endpoint carries the policy and that `/me` is the only exemption.
- **The answer** is ProblemDetails `403 user.not_active` with `accountStatus` (`Pending`, `Rejected`, `Deactivated`), written by a custom `IAuthorizationMiddlewareResultHandler`. The extension is named `accountStatus` because ProblemDetails already uses `status` for the HTTP status code.
- **Cost:** none extra. `CurrentUser` caches the caller's id and status per request, so the gate and the use cases share one lookup.

### Approvals skip inactive holders

`IOrganizationDirectory.GetActiveHoldersAsync` returns **Active** holders only. A position held only by a pending or deactivated user reads as vacant, and routing skips past it, exactly like an inactive position. Requests already waiting at such a step stay there until an admin fills the position; this is the existing "vacant after submit" limitation.

### Concurrency: a status counter, not a rowversion (amends ADR-004 for this table)

- `AppUser.StatusVersion` goes up by one with every status change. It is an EF **concurrency token**: EF adds `WHERE StatusVersion = @original` to every update of the row. The ETag is `"v{StatusVersion}"`.
- This reverses, for this table only, an alternative ADR-004 rejected ("a `Version` int maintained by the application"); ADR-004 Amendment 1 records it.
- **Why not a rowversion?** SQL Server bumps a rowversion on *every* write, including the `LastSeenAtUtc` update a user's own sign-in makes (at most every 15 minutes). An admin approving a user who happens to be signed in would get a false 412.
- **Last-seen writes bypass the change tracker:** `ExecuteUpdate`, one column, no concurrency check. Signing in never collides with an admin's change and never changes the ETag.
- **If-Match is optional** on these actions, as for other actions in ADR-004: stale → `412 concurrency.stale`; two admins racing → `409` (`user.invalid_transition` or `concurrency.conflict`).

### Email collisions at first sign-in (ISSUE-027)

`AppUsers.Email` is unique. A new subject whose token carries an email another account already has used to fail with a 500: the unique-index error was mistaken for "another request created me first".

Now Core checks which case it was. If it was a different account's email, the new account is created **without** the email (Pending, so an admin sees it). It is **never linked by email**: linking accounts on a matching email is a known account-takeover route.

## Consequences

- **Breaking:** inactive users get 403 on everything except `/me`. `UserDto.isActive` becomes `status` (plus `statusReason`, `statusChangedBy`, `statusChangedAtUtc`, `createdAtUtc`, `eTag`). `MeDto` gains `status`. No clients exist yet.
- **Deactivating in ForgeSuite doesn't disable the Keycloak login.** The person can still sign in, but the API refuses them. To stop the sign-in too, disable the user in Keycloak as well.
- Roles still come from the token: an approved user keeps exactly the roles Keycloak gives them. **Status** (ForgeSuite: may they work here?), **roles** (token: what may they do?) and **positions** (organisation: whose requests do they approve?) are three separate things.
- **Integration tests:** `CreateClientAs` pre-creates an Active account; `CreatePendingClientAs` starts the way a real registration does.
- **No audit table for account changes yet.** Only the last change is kept; U5 or later can add a history like FlowForge's.

## Alternatives considered

- **Keep the default policy and add `Policy = "ActiveUser"` to every `[Authorize(Roles = …)]`:** works until someone forgets one, and then that endpoint is open to unapproved users. Rejected: it fails open.
- **A middleware after `UseAuthorization` that checks the status:** works, but it sits outside the authorization system: no policy, no `[AllowInactiveUser]` metadata, harder to test per endpoint. Rejected.
- **Approval in Keycloak instead (accounts disabled until an admin enables them):** possible, but the decision then lives outside ForgeSuite, without the reason, position assignment or the "awaiting approval" page. Rejected for now; it could be added on top later.
- **Rowversion as in ADR-004:** see above (false 412s from sign-in). Rejected for this table only.
- **Turning the gate off in tests:** simpler, but tests would no longer run the production policy (user decision 3a).
