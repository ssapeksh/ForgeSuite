# ADR-001: Identity provider and roles model

- **Status:** Accepted
- **Date:** 2026-10-19

## Context

FlowForge needs to know **who** is calling: to fill `CreatedBy` and `DecisionBy`, to restrict who may approve, and to enforce segregation of duties. Today the controller uses a hard-coded development actor ID, and there is no authentication at all.

Constraints and inputs:
- One developer, no identity infrastructure yet; Docker arrives in Phase 7.
- The [Database Design](../ForgeSuite_Database_Design.md) §3 already models a `core` schema: `AppUser` (with `ExternalSubjectId` = the provider's `sub` claim, mapped to an internal `Guid`), `Role` and `UserRole`. Module tables store that internal `Guid` (`CreatedBy`, `DecisionBy`, `ActorId`).
- The sources disagree on role names. The Implementation Plan says *Creator / Approver / Admin*; the Database Design says *Requester / Approver / InventoryOperator / SupportAgent / Admin*.
- The rule "a creator may not approve their own request" is implied but not written anywhere (see the analysis gap "Self-approval rule not stated").

## Decision

### Authentication
- **JWT bearer tokens**, validated by ASP.NET Core's standard `JwtBearer` handler. The API never issues tokens and never stores passwords.
- **Development:** tokens come from **`dotnet user-jwts`**, e.g. `dotnet user-jwts create --name alice --role Requester`. The tool stores the signing key in User Secrets and writes the issuer/audience settings into `appsettings.Development.json`.
- **Production (Phase 7):** an external OpenID Connect provider (Keycloak in Docker Compose, or Entra ID). Switching needs **configuration only** (`Authority`, audience, claim mapping), not code.
- **Integration tests** use real signed JWTs with a test-only key, so they exercise the same validation pipeline as production. There is no fake "always authenticated" handler.

### Roles
- Roles follow the Database Design: **`Requester`, `Approver`, `InventoryOperator`, `SupportAgent`, `Admin`**. This replaces *Creator* from the Implementation Plan. *Creator* is a **relationship** to one request (`CreatedBy`), not a role, and the self-approval rule is about that relationship.
- Roles are **additive**: one user may hold several.
- The **token is the source of truth for roles** (the `role` claim). `core.UserRole` is **not built** until a real need appears (e.g. managing roles without a provider). The Database Design is updated to say so.
- `Admin` manages configuration (request types, API clients). It does **not** implicitly include `Approver`, so admins can't bypass approval controls.

### User identity inside ForgeSuite
- A new **`Core` module** owns the `core` schema and `AppUser`. On a user's first authenticated request it creates (just-in-time) an `AppUser` row keyed by `ExternalSubjectId` = `sub`, and updates `LastSeenAtUtc` after that.
- Modules get the caller through a small **`ICurrentUser`** abstraction in BuildingBlocks (`UserId` as the internal `Guid`, `IsInRole`), implemented by the Core module. Modules never read claims or `core` tables directly, so module boundaries hold (ADR-002).

### Authorization rules
| Action | Requirement | Failure |
|---|---|---|
| Create, update or submit a request | `Requester` **and** (for update/submit) the caller is the creator | `403` |
| Approve or reject a request | `Approver` **and the caller is not the creator** | `403` |
| Any endpoint without a valid token | — | `401` |

- The self-approval rule is enforced **in the domain** (`Approve`/`Reject` receive the approver's ID and compare it with `CreatedBy`), and also by an authorization policy for a clean `403`. The domain check is what guarantees the rule on every path: API, background jobs and other modules.
- Health endpoints stay anonymous; everything under `/api` requires authentication by default (a fallback policy), so a forgotten `[Authorize]` fails closed.

## Consequences

- No login UI until Phase 6/7; developers create tokens from the command line. This is acceptable because the frontend comes later.
- The dev signing key lives in User Secrets, per machine, never in the repo.
- The internal `Guid` user ID stays stable even if the identity provider changes; only `ExternalSubjectId` values would need remapping.
- Phase 1 work this creates: the Core module and `AppUser` migration, `ICurrentUser`, JwtBearer configuration, policies, a test token helper, the `Approve(approverId, …)` domain change, and removal of the hard-coded actor ID.
- Docs to align in Phase 1: Implementation Plan role names; Database Design §3 (no `UserRole` table yet).

## Alternatives considered

- **ASP.NET Core Identity (`MapIdentityApi`):** a real login flow and password handling, but it issues its own (non-standard) bearer tokens, adds `AspNet*` tables, and means migrating away later when an external provider arrives.
- **External OIDC provider now (Keycloak/Entra):** the most production-like, but it pulls Docker and provider setup forward into Phase 1 before any business feature exists. Deferred to Phase 7; this decision keeps that path config-only.
- **Roles stored in `core.UserRole` instead of the token:** lets ForgeSuite manage roles itself, but creates two sources of truth once a provider is added. Deferred (YAGNI).
- **Fake authentication handler in integration tests:** simpler to set up, but it skips the token validation that production relies on.

## Amendment 1 (2026-10-19): organisation structure, ADR-009

- **Departments now exist,** together with positions and assignments, owned by the Core module and managed in ForgeSuite (ADR-009). The "`Department` arrives when a feature needs it" deferral is over.
- **Approval rights come from the organisation hierarchy, not from the `Approver` role.** FlowForge will route each approval step to a *position* (one level up from the creator's position for now; configurable flows in ADR-010), and any current holder of that position may decide. The `Approver` role stays defined for possible non-hierarchical uses, but FlowForge doesn't check it.
- **Roles still come from the token** and mean *global capabilities*: `Requester` (raise requests), `Admin` (manage the organisation and, later, approval flows), `InventoryOperator`, `SupportAgent`. `core.UserRole` remains unbuilt.
- **Self-approval is checked per person** (`AppUser`), so a user holding several positions can't approve their own request from another position.

## Amendment 2 (2026-10-20): Keycloak in development now, [ADR-011](ADR-011-keycloak-for-development.md)

- **The external provider arrives early.** Development uses a local Keycloak (Docker) instead of `dotnet user-jwts`, because the UI needs real sign-in, registration, email verification and password reset. As decided above, the switch is **configuration only** (`Authority`, audience); integration tests keep signing their own tokens.
- **Users can register themselves**, but ForgeSuite keeps an approval status on `AppUser` (Slice U2). Roles still come from the token; new accounts get `Requester` by default.
- Existing `AppUser` rows created under `dotnet user-jwts` subjects are re-linked to Keycloak ids, keeping their internal id, as "Consequences" above anticipated.

## Amendment 3 (2026-10-20): account approval, [ADR-012](ADR-012-user-account-lifecycle.md)

- **A valid token is no longer enough.** The caller's `AppUser` must also be **Active**. Self-registered users start **Pending** until an admin approves them; the other statuses are Rejected and Deactivated. Everything except `GET /api/users/me` answers `403 user.not_active` otherwise.
- **The gate is an authorization policy** applied to every controller endpoint, so it also covers `[Authorize(Roles = …)]` endpoints, which skip the default policy.
- Roles still come only from the token. **Status** (may they work here?), **roles** (what may they do?) and **positions** (whose requests do they approve?) stay separate.

## Amendment 4 (2026-10-20): request visibility, [ADR-013](ADR-013-request-visibility.md)

- **A third layer.** Authentication says who you are. Account status (ADR-012) says whether you may work here. **Object-level rules** say which requests you may see: your own, those routed to a position you hold, those you decided; Admins see all.
- Invisible requests answer **404**, through reads and commands, so the API never confirms they exist.

## Amendment 5 (2026-11-15): Admin holds every role's permissions

- **Decision (user, 2026-11-15):** an `Admin` may do everything any role may do. Until now stock commands (receipts, issues, adjustments, transfers, reserve / release / consume) were `InventoryOperator` only, and raising, editing and submitting requests was `Requester` only (the demo admin had `Requester` through the realm's default roles, an admin without them didn't).
- **How: Admin is listed on every role gate**, not granted by a global bypass. Each `[Authorize(Roles = …)]` still says who may call it (`CatalogAccess.StockKeepers`, FlowForge's `Raisers`), and `AdminAccessTests.EveryRoleGatedEndpoint_LetsAdminIn` fails when any role-gated endpoint leaves Admin out, so a new endpoint can't forget. The web app mirrors it (`stockKeepers` in `auth/roles.ts`). Rejected: an authorization handler or claims transformation that lets Admin pass any role check: less code, but every role list would stop telling the truth.
- **Not a role question, so unchanged:** approving or rejecting needs the position the step waits for, and nobody approves their own request (ADR-009, ADR-010). An admin who should approve is given that position under Admin › Users. Rejected: an admin override of approvals (it would break separation of duties and the "approved as …" record).
