# ADR-009: Organisation model (departments, positions, assignments)

- **Status:** Accepted, amended 2026-10-31 (re-parenting is serialised, ISSUE-024) and 2026-11-03 (directory reads for IncidentHub, ADR-017)
- **Date:** 2026-10-19

## Context

Requests have to be approved by the right person, and the business wants that person to come from the organisation's structure, not from a global role. The requirement (2026-10-19):

- departments form a **tree** (sub-departments),
- each department has its own **reporting levels** (e.g. Engineer → Team Lead → IT Manager → Head of IT),
- approval follows that hierarchy (for now one level up; configurable flows later, ADR-010),
- the structure is **managed in ForgeSuite**, so it works with any identity provider.

Multi-step approvals were previously out of scope (Project Scope, "future features"); this ADR brings them in. One open question was how to model a person who holds **more than one position**. The industry research is below.

## Decision

### Model (Core module, `core` schema)
| Table | Purpose |
|---|---|
| `Departments` | `Code` (unique), `Name`, `ParentDepartmentId` (self-reference, null = top level), `IsActive` |
| `Positions` | A seat in the hierarchy: `DepartmentId`, `Title`, `Rank` (seniority, higher = more senior), `ReportsToPositionId` (self-reference; may point into a parent department), `IsActive` |
| `PositionAssignments` | A user holding a position: `UserId`, `PositionId`, `IsPrimary`, `StartsOnUtc`, `EndsOnUtc` (null = active) |

- **Positions, not people, form the hierarchy.** People hold positions through assignments, so the chart survives joiners and leavers, and a vacant position is visible (approvals skip past it; see ADR-010).
- **One login per person, many assignments.** A user may hold several positions; **exactly one active assignment is primary**. Requests will record which assignment they were raised under. Separation of duties (e.g. "you can't approve your own request") is checked per **person** (`AppUser`), never per login.
- Rules live in the domain (`Department`, `Position`, `UserAssignments`): no cycles in the department tree or the reporting chain, nothing under inactive parents, deactivate (never delete) only when nothing active depends on it, and exactly one primary. The database backs them up with foreign keys and filtered unique indexes (`one active primary per user`, `one active assignment per user and position`).
- **Storage: adjacency list** (`ParentDepartmentId`, `ReportsToPositionId`). Ancestors are found by walking up one level per query (`MaxDepth` guard); the trees are a few levels deep. A recursive CTE is the upgrade path if they grow.
- **Users can be pre-provisioned** by an Admin (`POST /api/users`, keyed by the token's `sub`), so positions can be assigned before someone first signs in; their first sign-in reuses that row (ADR-001 just-in-time provisioning).
- **Other modules** read the structure only through `IOrganizationDirectory` in the `ForgeSuite.Contracts` project (see ADR-002 amendment).
- Admin endpoints (`Admin` role): `/api/org/departments`, `/api/org/positions`, `/api/org/assignments`, `/api/users`. Any signed-in user may read the department tree, positions, and their own profile (`GET /api/users/me`).
- A Development-only, idempotent **demo seeder** (`Seed:DemoOrganization=true`) creates a small IT/Finance organisation whose users match the demo accounts of the local Keycloak realm (originally `dotnet user-jwts` names; re-linked since ADR-011).

### Industry research: one person, several positions
| System | Model |
|---|---|
| Workday | One worker and one login; extra positions are *additional jobs*, one is *primary*; approvals can route per job's manager |
| Oracle HCM | One person, several *assignments*, exactly one primary; the supervisor hierarchy is built from assignments |
| SAP SuccessFactors (concurrent employment) | One Person ID, a user ID per employment, but one login username |
| Identity practice (Microsoft, Australian Cyber Security Centre) | Separate accounts only for privileged administration; never shared accounts |

Separate usernames per position were considered and rejected: two unlinked accounts let one person create a request with one and approve it with the other.

Sources: [Workday primary position](https://doc.workday.com/admin-guide/en-us/human-capital-management/absence/time-off/examples-time-off-setup/example--identify-primary-position-for-time-off--a.html) · [Workday add additional job](https://it.tamus.edu/workdayservices/job_aid/add-additional-job/) · [Oracle assignments](https://docs.oracle.com/en/cloud/saas/human-resources/fawhr/assignments.html) · [Oracle hierarchy per assignment](https://docs.oracle.com/en/cloud/saas/human-resources/24c/fawhr/why-do-some-people-appear-more-than-once-in-my-organization.html) · [SAP KBA 2436222](https://userapps.support.sap.com/sap/support/knowledge/en/2436222) · [ACSC restrict admin privileges](https://www.cyber.gov.au/business-government/small-business-cyber-security/small-business-hub/small-business-cloud-security-guides/technical-example-restrict-administrative-privileges)

## Consequences

- Approval rights come from the structure (ADR-001 amendment); someone has to maintain the structure (Admin endpoints now, screens in Phase 6).
- A request raised by a user with no position, or with no filled position above them, can't be submitted (ADR-010 defines the 409).
- A position that becomes vacant **after** a request was submitted needs an admin to fill it until a "re-route" feature exists.
- Pre-provisioning by `sub` works with dev tokens and providers where the `sub` is known in advance. With Keycloak or Entra ID, provisioning by verified email is the Phase 7 follow-up. **Never match on unverified email**: anyone could claim it.
- Walk-up queries cost one round trip per level; fine for shallow trees.
- **Re-parenting is serialised (amendment 2026-10-31, ISSUE-024).** A cycle check reads a chain of *other* rows, so two re-parentings at the same moment could each pass and together form a loop (write skew). Changing a position's `ReportsTo` or a department's parent now runs in one transaction holding an exclusive SQL Server application lock per tree (`sp_getapplock` on `core.reporting-lines` / `core.department-tree`), taken before the chain is read. The second change waits, then sees the new chain. If the lock isn't free within `Organization:StructureLockTimeout` (5 s), the API answers `409 org.change_in_progress`. Renames, rank changes and creates don't take the lock (a new node has nothing below it, so it can't close a loop). Rejected: `SERIALIZABLE` (range locks, deadlocks needing retries), `UPDLOCK, HOLDLOCK` hints (every reader must remember them), a closure table (much bigger change).

- **Directory reads for IncidentHub (amendment 2026-11-03, ADR-017).** `IOrganizationDirectory` gained `GetDepartmentByCodeAsync` and `GetActiveMembersAsync` (Active users holding active positions in a department sub-tree), so IncidentHub can find its support team without reading the core schema. P3-3 added `GetDisplayNamesAsync(userIds)` (names for any account status, since history shows people who have left), so IncidentHub's responses can name reporters, assignees and actors.

- **Assignments: names, audit columns, no row version (amendment 2026-11-11, P6-4a).** Admin › Users needed assignments with names, so `GET /api/org/assignments` (and each command's answer) carries the user's, the position's and the department's names, joined inside Core. Assignments record who assigned them and who changed them last (`CreatedBy`/`UpdatedBy` via `IAuditable`, migration `AddAssignmentAuditColumns`; earlier rows are the system, `Guid.Empty`). They get **no** row version: each command is a one-way change (assign, make primary, end), already guarded by the filtered unique indexes (one active primary per user, one active assignment per user and position) and by domain checks (`assignment.ended`). Two admins promoting different assignments of one user at the same moment: the second save trips the one-primary index and gets `409 conflict.duplicate` (test `UserAdminApiTests`, made deterministic with a pause after the read). Departments and positions got row versions in P6-4b (ADR-004 amendment 2), together with `CreatedBy`/`UpdatedBy` and **reactivate** endpoints: a department comes back only under an active parent (409 `department.parent_inactive`), a position only in an active department and reporting to an active position (409 `position.department_inactive`, `position.manager_inactive`).

## Alternatives considered

- **Departments and managers from token claims** (e.g. Entra ID `department`/`manager`): less to build, but it needs a real identity provider, can't express custom chains, and drifts from what ForgeSuite shows.
- **A manager pointer on each user** (`AppUser.ManagerId`): simpler, but the hierarchy breaks whenever a manager leaves, and vacancies are invisible.
- **`hierarchyid` or a closure table** for the trees: faster ancestor queries, but SQL Server-specific or write-heavy; not needed at this size.
- **A separate login per position:** rejected (see the research).
