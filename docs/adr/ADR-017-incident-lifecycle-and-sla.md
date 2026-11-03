# ADR-017: Incident lifecycle, SLA semantics and the support team

- **Status:** Accepted
- **Date:** 2026-11-03
- **Context slice:** Phase 3 · P3-1a (`feature/incidenthub-core`); P3-1b (lifecycle commands), P3-2 (escalation) and P3-3 (web) build on it
- **Relates to:** [ADR-001](ADR-001-identity-and-roles.md) (roles), [ADR-004](ADR-004-optimistic-concurrency.md) (If-Match), [ADR-009](ADR-009-organization-model.md) (organisation, contract amendment below), [ADR-013](ADR-013-request-visibility.md) (visibility pattern), [ADR-016](ADR-016-background-jobs-in-process.md) (escalation job host)

## Context

IncidentHub tracks operational problems from report to closure and measures them against SLA targets. The design documents left two questions open since Phase 0 (Technical Overview, open decision 4): **can an incident be reopened**, and **what event satisfies the SLA "response" target**? Two more came up while planning: who may be **assigned** an incident, when roles live only in the token (the API can't check someone *else's* role), and who may **see** one.

## Decision

### 1. Lifecycle (transition table)

| From → To | Who | Notes |
|---|---|---|
| (report) → New | any active account | deadlines copied from the policy now |
| New → Assigned | SupportAgent, Admin | sets `FirstRespondedAtUtc` on the first assignment |
| Assigned → Assigned (reassign) | SupportAgent, Admin | assignment history |
| Assigned → InProgress | the assignee, Admin | |
| InProgress → Assigned (reassign) | SupportAgent, Admin | |
| InProgress → Resolved | the assignee, Admin | sets `ResolvedAtUtc` |
| Resolved → InProgress (**reopen**) | the reporter, SupportAgent, Admin | clears `ResolvedAtUtc`; the resolution deadline does **not** move |
| Resolved → Closed | the reporter, SupportAgent, Admin | final; no auto-close yet |

Every change is recorded by the incident itself in `IncidentStatusHistory` (and `IncidentAssignmentHistory`), in the same transaction (the Slice D pattern). Changes need `If-Match` (ADR-004). P3-1a builds reporting (→ New); the rest of the table is P3-1b.

### 2. SLA semantics

- **24/7, UTC, no pauses.** Deadline = reported-at + target minutes (`TimeProvider`). No business calendar (a documented future feature).
- **Snapshot:** both deadlines and the policy id are copied onto the incident when it's reported; a later policy change never moves an open incident's deadlines.
- **Policy choice:** the enabled, already effective policy for the incident's priority **and category**; else the priority's default (no category); else none. Without a policy the incident has no deadlines and is never overdue, and the history says so. A filtered unique index keeps one enabled policy per (priority, category), and so one default per priority.
- **Response is met by the first assignment** (decision 2a): taking ownership is the acknowledgement. Rejected: the first agent comment (comments can be noise), moving to InProgress (too late a signal).
- **Priority change** (P3-1b): agents may change it; both deadlines are recalculated from the reported-at time under the new priority's policy and the change is logged.
- **Overdue** = open (not Resolved/Closed) and (no response yet and past the response deadline, or past the resolution deadline).

### 3. Who can be assigned: the support team (decision 3a)

The support team is **the Active holders of positions in the support department and the departments below it**, read through `IOrganizationDirectory`. The department code is configuration: `IncidentHub:SupportDepartmentCode` (default `IT-SUP`). *Acting* on incidents (assigning, changing status) needs the `SupportAgent` role or `Admin` from the token; *being assignable* needs the organisation membership. Rejected: any active user (incidents could land on someone who can't work them), self-assignment only (no triage).

Escalation (P3-2) follows the assignee's reporting chain upwards, skipping vacant positions as approvals do.

### 4. Visibility (decision 4a)

An incident is visible to its **reporter**, its **assignee**, and every **SupportAgent** and **Admin**. Everyone else gets the same 404 as for an id that doesn't exist; lists and counts are filtered in SQL (`IncidentVisibility.VisibleTo`, the ADR-013 pattern).

### 5. Numbers and reference data

- Incident numbers come from a SQL `SEQUENCE` (`incidenthub.IncidentNumbers`, from 1001) as the column default, shown as `INC-1001`. Parallel reports never collide; gaps after a rolled-back insert are normal and harmless.
- Categories, SLA policies and escalation levels are seeded by the migration with fixed ids and read-only through the API (decision 8a).

### Amendment to ADR-009 / ADR-002: two read methods on `IOrganizationDirectory`

`GetDepartmentByCodeAsync(code)` and `GetActiveMembersAsync(departmentId)` (Active users holding active positions in the department sub-tree). Still read-only, still no module reads the core schema directly.

## Consequences

- Reporting is open to everyone, so the queue can contain noise; agents triage (priority, category) in P3-1b.
- The support team is maintained in the organisation (positions), not in Keycloak; giving someone the `SupportAgent` role without a support position lets them work incidents but not be assigned them. Both are needed for a full agent.
- A reopened incident that is already past its resolution deadline stays overdue: honest, and it keeps reopen from resetting the clock.
- No pause states: an incident waiting on the reporter still burns SLA time (future: pause/resume with history).
- Incident creation isn't idempotent (no `Idempotency-Key`): a client retry can create a duplicate. Acceptable for people; Phase 5 integrations will pass a source reference.

## Alternatives considered

- **Reopen with a new linked incident** (no reopen): clean metrics, but loses the conversation; most service desks allow reopening.
- **Pause the SLA on reopen:** fairer to agents, more states and rules; not needed yet.
- **Roles stored in the database** (synced from the token at sign-in): would let the API check others' roles, but stale until the next sign-in and duplicates Keycloak.
- **Hangfire/Quartz for escalation:** the ADR-016 host is enough; escalation idempotency comes from a unique index.
