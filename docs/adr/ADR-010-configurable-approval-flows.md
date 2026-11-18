# ADR-010: Configurable approval flows

- **Status:** Accepted
- **Date:** 2026-10-20

## Context

ADR-009 put approvals on the organisation hierarchy, and Slice B1 shipped one code-defined flow: **one step, one level up** the requester's reporting line. The business also wants approval to depend on the request (scope change 2026-10-19, ISSUE-014). For example, a large IT purchase should go to the manager and then to the Head of Finance, while a small one needs only the manager. The deciding facts are the request's **department** (including sub-departments), **request type**, **amount** and **priority**.

Admins have to be able to change this without a code change or a deployment. Changing a flow must not reroute requests that are already being approved.

## Decision

### Model (FlowForge module, `flowforge` schema)
| Table | Purpose |
|---|---|
| `ApprovalFlows` | One row per **version** of a flow: `Key` (stable, lower-case, URL-safe), `Name`, `Version`, `IsCurrent`, `IsActive`, `CreatedAtUtc`. Unique on (`Key`, `Version`) |
| `ApprovalFlowSteps` | `StepNumber`, `Name`, `Kind`, and one parameter column per kind (`LevelsUp`, `MinRank`, `PositionId`). A check constraint makes each kind use exactly its own column |
| `ApprovalFlowRules` | `EvaluationOrder` (unique among active rules), `FlowKey`, and the conditions `DepartmentId`, `RequestTypeId`, `MinAmount`, `MaxAmount`, `Priority`, where null means "any". Plus `Name` and `IsActive` |
| `BusinessRequests` | gets one new column, `ApprovalFlowVersion`, next to the existing `ApprovalFlowKey` |

The **default flow** (`default`, version 1, "Manager approval", one level up) is reference data seeded by the migration, like `RequestTypes`. It can be edited (each edit adds a version) but not deactivated.

### Choosing a flow
At submit time, active rules are tried in `EvaluationOrder` and **the first match wins**. If no rule matches, the default flow is used. A rule matches when every condition it sets holds:
- **Department:** the request's department or any department above it. A rule for IT also covers IT-INFRA, using the ancestry from `IOrganizationDirectory.GetDepartmentAncestryAsync`.
- **Request type and priority:** equal.
- **Amount:** `MinAmount ≤ amount < MaxAmount`. The lower limit is inclusive and the upper exclusive, so adjacent bands (0–50,000, 50,000–…) never overlap. A request without an amount never matches a rule that sets amount limits.

### Step kinds (Strategy pattern)
| Kind | Parameter | Approver position |
|---|---|---|
| `ReportingLine` | `levelsUp` (1–10) | N positions up the requester's reporting line |
| `UpToRank` | `minRank` | The nearest position up the reporting line with rank ≥ `minRank`. **One** approver at that rank, not every manager on the way up |
| `FixedPosition` | `positionId` | That position, e.g. Head of Finance, wherever it sits |

Each kind has its own `IApproverResolver` class, and adding a kind means adding a class. All kinds share the **skip-up rule** from ADR-009. A position that is vacant, inactive or held only by the requester is skipped, and the next position up its reporting line is used instead. For `FixedPosition`, that means the chain above the fixed position. If nothing is left, submit fails with `409 request.no_approver`, explaining what was skipped.

**Duplicate approvers are merged.** If two steps resolve to the same position, the later step is dropped, the earlier one gets a note ("Also covers 'Finance approval'…"), and the remaining steps are renumbered. Example: a Finance Analyst's manager *is* the Head of Finance, so a "manager, then Head of Finance" flow becomes one step. SAP and Coupa call this "skip duplicate approvers".

### Versioning and snapshots
- **Copy-on-write.** `PUT /api/approval-flows/{key}` adds version N+1 and marks N as no longer current. Old versions stay unchanged and can be listed at `GET …/{key}/versions`.
- Rules point at the flow **key**, so they always use the current version.
- At submit, a request stores the flow key and version **and** its resolved steps (`RequestApprovalSteps`, B1). Editing or deactivating a flow never changes a request already in approval.
- A flow can't be deactivated while an active rule points at it (`409 flow.in_use`). A rule can't point at an unknown or deactivated flow.

### Validation when an admin saves
- A step must use exactly its kind's parameter (`400 flow.step_parameters`). A flow has 1–10 steps.
- A `FixedPosition` must name a position that exists (`400 flow.position_unknown`) and is active (`409 flow.position_inactive`).
- A rule's department must exist and be active. Its request type must exist. Its evaluation order must be free among active rules (`409 flow_rule.order_taken`).
- Department and position ids belong to the core schema, so they have no cross-schema foreign keys (ADR-003). They are checked through `IOrganizationDirectory`, which gains `GetPositionAsync` and `GetDepartmentAsync`.

### API
- `GET /api/approval-flows`, `GET …/{key}`, `GET …/{key}/versions`: anyone signed in.
- `POST /api/approval-flows`, `PUT …/{key}`, `POST …/{key}/deactivate`: `Admin`.
- `GET /api/approval-flow-rules[?includeInactive=true]`, `GET …/{id}`: anyone signed in.
- `POST/PUT /api/approval-flow-rules`, `POST …/{id}/deactivate`: `Admin`.
- Each step is sent flat: `{ "name", "kind", "levelsUp" | "minRank" | "positionId" }`.
- Request responses also return `approvalFlowVersion`.

## Consequences

- Approval routing can be changed at runtime by admins and is fully explainable afterwards: flow key, version and per-step notes.
- Rules can overlap, and only the first match counts. The rules list is returned in evaluation order, but there is **no overlap warning** yet (known gap). **Partly closed in P6-5b** (amendment 2): the admin screen marks a rule that an earlier active rule always beats; the API still accepts it.
- Two admins editing the same flow at the same moment: only one new version is created. Since Slice C ([ADR-004](ADR-004-optimistic-concurrency.md)) the loser gets 412 (stale `If-Match`) or 409 (a race caught at save), no longer a 500.
- A `FixedPosition` that is deactivated *after* a flow is saved is treated as vacant at submit, so routing goes up from it. Admins see this in the step note.
- Submit now reads rules and flows: one query per rule check plus the existing directory walks. That's fine for tens of rules. Cache the rules if that grows.
- The step-kind mapping lives in two places: the domain (`ApprovalFlowStep.Rule`) and the API DTO. A new kind touches both, plus one resolver class.

## Alternatives considered

- **A workflow engine (Elsa, Camunda, Workflow Core).** Too heavy for three step kinds. It brings its own persistence and versioning model, and would hide the domain rules this project is meant to show.
- **Steps stored as a JSON column on the flow.** Fewer tables, but no check constraint per kind, and it's harder to query (e.g. "which flows use position 12?").
- **EF Core table-per-hierarchy subclasses per step kind.** It works on the same table, but adds mapping ceremony for one int parameter each. Rule records plus columns are simpler.
- **"Most specific rule wins" instead of an explicit order.** It looks clever, but admins can't predict it. An explicit order is easy to reason about and to test.
- **A rule expression language (e.g. `amount > 50000 && type == 'PURCHASE'`).** Powerful, but it needs a parser, sandboxing and its own tests. Fixed conditions cover the stated needs.
- **Editing flows in place.** Simpler, but it loses the record of which definition routed a request. Versions cost one row per change.
- **`UpToRank` as "every manager up to that rank".** A real pattern (approval up to an authority limit), but one flow step would then become several request steps. It can be added later as a separate kind (`ChainUpToRank`) without changing the existing ones.

## Amendment 1 (2026-11-15): who saved each version, reactivate, the admin screen (P6-5a)

- **Audit columns:** `ApprovalFlows` and `ApprovalFlowRules` record `CreatedBy`/`UpdatedBy` (`IAuditable`, migration `AddApprovalFlowAuditColumns`). Because every edit is a new version row, a version's `CreatedBy` **is** its author ("version 3 by Ada"); `UpdatedBy` is whoever last changed that row (deactivated, reactivated, or replaced it by saving the next version). Existing rows, including the seeded default flow, are the system (`Guid.Empty`). Names come from `IOrganizationDirectory.GetDisplayNamesAsync`: FlowForge doesn't read Core's tables (ADR-002).
- **Reactivate:** `POST /api/approval-flows/{key}/reactivate` (Admin, If-Match optional) brings a deactivated flow back without a new version. A deactivated flow still can't be edited (`409 flow.inactive`): reactivate first.
- **Admin › Approval flows** (web, P6-5a): the flows, each flow's steps in words, its version history, and a step editor that sends only each step's kind parameter. Rules get their screen in P6-5b, with an advisory "this rule can never match" warning (the gap noted under Consequences).

## Amendment 2 (2026-11-15): rule reactivate and the "never used" warning (P6-5b)

- **Reactivate:** `POST /api/approval-flow-rules/{id}/reactivate` (Admin, If-Match optional). A rule comes back only if it could be created as it is today: its flow is active (409 `flow_rule.flow_inactive`), its department, if any, is active (409 `flow_rule.department_inactive`), and no other active rule has its evaluation order (409 `flow_rule.order_taken`). Deactivated rules still can't be edited; reactivate first.
- **"Never used" warning (P6-5 decision 6a):** Admin › Approval flows › Rules marks an active rule when an earlier active rule matches every request it would: each condition of the earlier rule is "any" or contains the later one's (department: the same or a parent department, using the tree; request type and priority: equal; amount: the earlier band contains the later band, and a band never contains "no band", since a request without an amount never matches a rule with limits). It is **advisory**: the API doesn't refuse such rules, because an admin may stage a rule before reordering. Rejected: a server-side refusal on save (a new contract, and stricter than first-match-wins needs); a warning only on exact duplicates (misses the common "broad rule first" mistake).
