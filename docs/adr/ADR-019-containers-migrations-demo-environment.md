# ADR-019: Containers, migrations and the Demo environment

- **Status:** Accepted
- **Date:** 2026-11-18
- **Context slice:** Phase 7 · P7-1 (`feature/api-container`); the gateway and web image (P7-2) and CI (P7-3) build on it
- **Relates to:** [ADR-003](ADR-003-schema-per-module.md) (one DbContext per module), [ADR-006](ADR-006-api-key-format-and-storage.md) (the pepper), [ADR-011](ADR-011-keycloak-for-development.md) (Keycloak; amended for the issuer in containers), [ADR-016](ADR-016-background-jobs-in-process.md) (jobs run in the API)

## Context

The scope asks for "repeatable startup" in Docker Compose and warns: *don't claim production readiness until secrets, configuration, health checks, logs, database migrations and rollback behaviour are addressed.* Until now the API ran only with `dotnet run` in Development. Migrations were applied by hand with `dotnet ef database update`, five times, against the developer's SQL Server Express.

To run in a container, the API needs answers to five questions:
1. Who applies the migrations, and when?
2. Which settings apply: Development's (seeders, OpenAPI pages, a fallback pepper) or Production's?
3. Which SQL login does it use?
4. How does it validate Keycloak's tokens, when "localhost" inside its container isn't Keycloak?
5. Where do its logs go, in what shape?

## Decision

### 1. Images
- **API:** a multi-stage Dockerfile (`backend/src/ForgeSuite.Api/Dockerfile`, context `backend/`). The SDK stage restores from the project files first, so the restore layer survives code edits, then publishes. The runtime stage is **`aspnet:10.0.14-noble-chiseled-extra`**: no shell, no package manager, non-root (`$APP_UID`), with ICU and time-zone data. Plain HTTP on 8080; TLS ends at the gateway (P7-2).
- **No `HEALTHCHECK` inside the image:** chiseled has no `curl`. Readiness (`/health/ready`, every module's database) is probed from outside: the smoke run now, YARP's active health checks from P7-2.
- **Base images are pinned to exact patch tags** at least two weeks old (.NET 10.0.14 / SDK 10.0.403; SQL Server 2022 CU27), and bumped deliberately. No `# syntax=` directive: it pulls a floating parser image from Docker Hub on every cold build.
- `.gitattributes` keeps `*.sh` and `Dockerfile` LF on every checkout.

### 2. Migrations: EF Core migration bundles in a one-shot `migrator` container
- `deploy/docker/migrator/Dockerfile` builds **one bundle per DbContext** with `dotnet ef migrations bundle`, using the `dotnet-ef` version pinned in `backend/dotnet-tools.json` (10.0.7, the EF Core packages' version; .NET 10 puts the tool manifest at the folder root, not in `.config/`).
- `migrate.sh` runs them in order (core → flowforge → stockpilot → incidenthub → devgate) and stops at the first failure.
- Compose starts the API **only after the migrator exits 0** (`depends_on: condition: service_completed_successfully`). A failed migration leaves the old API running (or none on a first start), never a new API on a half-migrated schema.
- Each bundle reads `ConnectionStrings__ForgeSuite` from the environment, **not `--connection`**, so the password isn't in the process list.
- **Framework-dependent bundles** on `aspnet:10.0.14-noble` (which has a shell). Self-contained bundles would carry five copies of the runtime (~350 MB) for nothing. (This deviates from the P7-1 plan's "self-contained"; the reason is size.)

### 3. Database and logins: least privilege
- A one-shot **`db-init`** container (the SQL Server image's own `sqlcmd`) runs [`deploy/docker/sql/init.sql`](../../deploy/docker/sql/init.sql) as `sa`. It creates the database and a **`forgesuite_app` login** with `db_datareader` and `db_datawriter`, and is idempotent (it also follows a changed password).
- The **migrator** connects as `sa`, because it changes the schema. The **API** connects as `forgesuite_app`: it can read and write data, but not create, alter or drop anything.
- What the app login needed beyond the two roles: see §Consequences (found by the smoke run, not guessed).

### 4. The `Demo` environment
- `ASPNETCORE_ENVIRONMENT=Demo` in the stack. It behaves like Production, with two exceptions:
  - the opt-in seeders (`Seed:DemoOrganization`, `Seed:DemoCatalog`) may run (`HostEnvironments.AllowsDemoData()`: Development or Demo);
  - `appsettings.Demo.json` sets `Https:Redirect=false` (TLS ends in front of the API) and JSON console logs.
- Everything else stays as in Production: **no OpenAPI pages**, and **a real pepper is required**, otherwise the API stops at start (ADR-006).
- **Topology settings live in `compose.yml`, not in `appsettings.Demo.json`**: the Keycloak URLs, the connection string and the seed flags. They depend on how the containers are wired, not on the environment's behaviour.
- Seeding stays in the API (one instance, idempotent seeders).

### 5. Keycloak's issuer in containers (amends ADR-011)
- Keycloak gets **one public URL**: `KC_HOSTNAME=http://localhost:8180`. Every token's `iss` is that, however Keycloak was reached. `KC_HOSTNAME_BACKCHANNEL_DYNAMIC=true` gives callers on the container network endpoint URLs they can reach.
- The API keeps `Authority` = the public issuer but sets **`MetadataAddress=http://keycloak:8080/realms/forgesuite/.well-known/openid-configuration`**, so it fetches discovery and keys over the network. It validates `iss` against the metadata's `issuer` (the public URL). Configuration only, no code (as ADR-001 promised).

### 6. Logs
- The built-in console logger's **JSON formatter**, set in `appsettings.Demo.json` (`FormatterName: json`, `IncludeScopes`, UTC timestamps). The correlation id (already a logging scope) appears in every line. No new package; `docker compose logs api` is the log view.

### 7. Ports and coexistence
- The stack is a separate Compose project (`forgesuite`), with its own volumes and its own localhost-only ports: API 5280 (until P7-2), Keycloak 8180, Mailpit 8125, SQL Server 14333. It runs beside `compose.dev.yml` (8080/8025) and the developer's SQL Server Express.
- Secrets come from `deploy/docker/.env` (git-ignored). Compose refuses to start with a clear message when one is missing (`${VAR:?…}`).

## Consequences

- One command builds and starts the stack, `docker compose -f deploy/docker/compose.yml up -d --build`, and `down -v` resets it. The data is the demo seed every time.
- `DemoEnvironmentTests` (6, red-proved by 6 planted bugs) pin the behaviour: Demo seeds and Production doesn't with the same flags; Demo has no OpenAPI document; Demo won't start without a pepper; HTTPS redirection follows `Https:Redirect`, and the Demo file turns it off.
- **App login grants: `db_datareader` + `db_datawriter`, nothing more.** The P7-1 smoke run, as `forgesuite_app` against a fresh stack, drove every path that might need more. All passed:
  - idempotent receipt and replay (unique-index insert, ADR-005);
  - a stock request approved with its reservation (`UPDLOCK` decision lock, ADR-008);
  - an incident numbered `INC-1001` (a SEQUENCE: `db_datawriter`'s UPDATE covers sequences, measured, ISSUE-103);
  - a department re-parented (`sp_getapplock`, ADR-009);
  - an API client registered, scoped, a key issued and used on the external API;
  - the seeders and background jobs.

  Probed directly, the login is refused `CREATE TABLE`, `ALTER TABLE`, `DROP TABLE` and `TRUNCATE`.
- **Idempotent start:** a second `up` applies no migrations ("already up to date" for all five), and the seeders add nothing (every demo row once). EF Core 9+ also takes `sp_getapplock '__EFMigrationsLock'` while migrating, so two migrators can't race.
- **Logs:** EF Core's `Executed DbCommand` (Information) made up 422 of the first 435 lines, so Demo raises `Microsoft.EntityFrameworkCore.Database.Command` to Warning (10 lines for the same run). What remains is worth reading:
  - an **Error on every idempotent replay**: EF logs the unique violation before the filter handles it (ISSUE-101; fixed the same day by looking the key up first, ADR-005 amendment 1);
  - a split-query warning (ISSUE-102, harmless);
  - two **Data Protection** warnings: keys are kept only inside the container, unencrypted. Nothing in ForgeSuite protects data with them (bearer tokens, no cookies), so they're harmless now. **A BFF or any cookie must first move the keys to shared, persistent storage** (Phase 7 decision 9a keeps that for later).
- **Image sizes:** API 269 MB (chiseled-extra); migrator 631 MB (it runs once per start and isn't exposed). A first build downloads about 3 GB of base images; afterwards a code change rebuilds the publish layer only.
- **Not production:** Keycloak runs `start-dev` (H2 database, HTTP); SQL Server is the Developer edition with `TrustServerCertificate=True` inside the network; secrets sit in a file. Production needs a managed database or SQL Server with real certificates, production-mode Keycloak (its own database and TLS), and a secret store. That's recorded for the Phase 7 review.
- **Rollback:** images are tagged `:local` and rebuilt from source. Migrations only move forward (no down-migrations are run). Rolling back code that a newer schema still supports is possible; rolling back the schema means restoring a backup. This is a documented limit of the demo stack.

## Alternatives considered

| Option | Why not |
|---|---|
| `Database.Migrate()` at API start-up | Several instances race to migrate; the app login would need DDL rights; a failed migration crash-loops the API. Microsoft's guidance is against it for production |
| Idempotent SQL scripts (`dotnet ef migrations script --idempotent`) run by `sqlcmd` | Works, but five generated scripts to keep in step; bundles are the same thing packaged as executables |
| Run the containers as `Development` | Hides missing production settings (pepper, OpenAPI off, logging), which is exactly what the stack should prove |
| `sa` for the API too | The API could drop tables; least privilege costs one script |
| `aspnet:10.0` (full) runtime image | A shell helps debugging, but means more packages to patch and a bigger attack surface; `docker compose logs` covers diagnosis |
| `curl` in the image for a `HEALTHCHECK` | Adds a tool to the image only to probe itself; the gateway probes readiness |
| Turn off issuer validation, or `extra_hosts` tricks mapping `localhost` | The first removes a security check; the second breaks for the browser or the API, depending on which way it maps |
| Serilog / OpenTelemetry for logs | Worth it with several services or a log backend; the built-in JSON formatter is enough for one API (Phase 7 decision 10a) |
