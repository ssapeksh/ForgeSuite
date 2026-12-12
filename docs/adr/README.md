# Architecture Decision Records

| ADR | Title | Status |
|---|---|---|
| [001](ADR-001-identity-and-roles.md) | Identity provider and roles model | Accepted, amended 2026-10-19 (approvals from hierarchy) and 2026-10-20 (Keycloak in dev, ADR-011; account approval, ADR-012; request visibility, ADR-013) |
| [002](ADR-002-module-layout.md) | Module layout and boundary enforcement | Accepted, amended 2026-10-19 (`ForgeSuite.Contracts`) |
| [003](ADR-003-schema-per-module.md) | One DbContext and SQL schema per module | Accepted |
| [004](ADR-004-optimistic-concurrency.md) | Optimistic concurrency: RowVersion, ETag, If-Match (412/428/409) | Accepted; `AppUser` uses a status counter instead (ADR-012) |
| [005](ADR-005-idempotency-key.md) | Idempotency-Key for stock commands: key and command in one transaction, replay, 422 on reuse | Accepted, amended 2026-11-18 (look the key up before inserting, so ordinary retries log no error; ISSUE-101) |
| [006](ADR-006-api-key-format-and-storage.md) | API keys: `fsk_{keyId}_{secret}`, HMAC-SHA256 with a pepper, shown once, revoke and rotate with grace, admin audit | Accepted; using keys: ADR-018 |
| [007](ADR-007-integration-test-database.md) | Integration-test database strategy | Accepted |
| [008](ADR-008-cross-module-approval-reservation.md) | An approved stock request reserves stock: reserve first then save, idempotent per request, all or nothing, one incident per shortage; contracts between modules | Accepted (Phase 5, complete: P5-1 request lines, P5-2 approval reserves, P5-3 shortage → incident), amended 2026-11-11 (decisions on one request serialised by a row lock) |
| [009](ADR-009-organization-model.md) | Organisation model: departments, positions, assignments | Accepted, amended 2026-10-31 (re-parenting serialised, ISSUE-024) and 2026-11-03 (two directory read methods, ADR-017) |
| [010](ADR-010-configurable-approval-flows.md) | Configurable approval flows | Accepted |
| [011](ADR-011-keycloak-for-development.md) | Keycloak for development; self-registration with approval; account emails; no SMS | Accepted, amended 2026-11-18 (the issuer when the API runs in a container: `KC_HOSTNAME` + `MetadataAddress`, ADR-019; Keycloak behind the gateway at `/auth`, ADR-020) |
| [012](ADR-012-user-account-lifecycle.md) | User account lifecycle and the active-user gate | Accepted |
| [013](ADR-013-request-visibility.md) | Request visibility (object-level authorization, closes ISSUE-013) | Accepted |
| [014](ADR-014-spa-authentication-and-tokens.md) | Web app sign-in and token handling: public PKCE client, sessionStorage, refresh-token renewal | Accepted, amended 2026-11-18 (CSP at the gateway; BFF still required before real data, ADR-020) |
| [015](ADR-015-inventory-ledger-guarded-updates.md) | Inventory ledger and concurrency: guarded atomic updates, append-only movements | Accepted, amended 2026-11-01 (lock order for transfers, P2-4; guarded reservation status, P2-5) |
| [016](ADR-016-background-jobs-in-process.md) | Background jobs inside the API process: periodic-job host, guarded writes instead of leader election | Accepted |
| [017](ADR-017-incident-lifecycle-and-sla.md) | Incident lifecycle, SLA semantics (24/7 snapshot, response = first assignment, reopen), support team from the organisation, visibility; lifecycle commands (P3-1b) | Accepted, extended 2026-11-04 (§6 lifecycle commands, §7 SLA queues and escalation, §8 names in responses) |
| [018](ADR-018-external-api-authentication-and-rate-limits.md) | External API: `ApiKey` scheme beside JWT, one gate per endpoint, one 401 for every refused key, scopes (403), per-client rate limits (429 + Retry-After, per instance), its own OpenAPI document | Accepted, amended 2026-11-06 (§Usage: buffered recording, reports, 90-day retention, P4-3) and 2026-11-18 (per-IP limits at the gateway, ADR-020) |
| [019](ADR-019-containers-migrations-demo-environment.md) | Containers, migrations and the Demo environment: multi-stage chiseled API image, EF Core migration bundles in a one-shot migrator, least-privilege app login, `Demo` = production settings + demo seeders, JSON logs | Accepted (Phase 7, P7-1) |
| [020](ADR-020-gateway-one-origin-security-headers.md) | The gateway: YARP as the one HTTPS origin for the web app, the API and Keycloak (`/auth`); CSP and security headers; HSTS (not for localhost); per-IP limits on `/external`; forwarded headers trusted from the stack network only; the web app on nginx | Accepted (Phase 7, P7-2) |
| [021](ADR-021-end-to-end-tests.md) | End-to-end tests: Playwright against the Docker stack through the gateway, one browser context per person, re-runnable with per-run ids, axe in a real browser, a CI job that builds and runs the stack | Accepted (Phase 7, P7-3) |
| [022](ADR-022-ui-iconography-and-theming.md) | UI iconography and theming: Lucide icons behind one module with Material-compatible props, MUI's own icons swapped in the theme; Light / Dark / Match system on a `data-mui-color-scheme` attribute, saved per browser, applied before first paint by an external script (CSP) | Accepted (UI-1, UI-2) |

Template: Context → Decision → Consequences → Alternatives considered.
