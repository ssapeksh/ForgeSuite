# Architecture Decision Records

| ADR | Title | Status |
|---|---|---|
| [001](ADR-001-identity-and-roles.md) | Identity provider and roles model | Accepted, amended 2026-10-19 (approvals from hierarchy) |
| [002](ADR-002-module-layout.md) | Module layout and boundary enforcement | Accepted, amended 2026-10-19 (`ForgeSuite.Contracts`) |
| [003](ADR-003-schema-per-module.md) | One DbContext and SQL schema per module | Accepted |
| [004](ADR-004-optimistic-concurrency.md) | Optimistic concurrency: RowVersion, ETag, If-Match (412/428/409) | Accepted |
| 005 | Idempotency-Key design | Planned (Phase 2) |
| 006 | API key format and hashing | Planned (Phase 4) |
| [007](ADR-007-integration-test-database.md) | Integration-test database strategy | Accepted |
| 008 | Cross-module approval → reservation scenario | Planned (Phase 5) |
| [009](ADR-009-organization-model.md) | Organisation model: departments, positions, assignments | Accepted |
| [010](ADR-010-configurable-approval-flows.md) | Configurable approval flows | Accepted |

Template: Context → Decision → Consequences → Alternatives considered.
