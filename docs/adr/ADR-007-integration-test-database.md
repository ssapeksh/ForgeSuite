# ADR-007: Integration-test database strategy

- **Status:** Accepted
- **Date:** 2026-10-19

## Context

The scope rules out the EF Core in-memory provider as proof of transaction or concurrency behavior, so integration tests need a real SQL Server. The original plan proposed Testcontainers, but Docker is not installed on the development machine. LocalDB is available locally but only on Windows, and the GitHub Actions runners are Linux.

## Decision

- Integration tests host the real API with `WebApplicationFactory<Program>` and run against a **real SQL Server**.
- Each test run creates a uniquely named database (`ForgeSuite_Tests_<guid>`), applies every module's migrations, and drops the database when the run finishes.
- The server comes from the `FORGESUITE_TEST_SQLSERVER` environment variable, which is a server-level connection string with no database name:
  - **Local:** unset, so the tests fall back to `(localdb)\MSSQLLocalDB`.
  - **CI:** a `mcr.microsoft.com/mssql/server:2022` service container in the GitHub Actions job.

## Consequences

- Tests exercise the real SQL Server behavior: migrations, constraints, transactions, rowversion.
- No Docker is needed locally. CI uses the same engine family as production.
- Tests in the shared collection reuse one database, so tests must not assume an empty table. For example, assert `TotalCount >= 1`, not `== 1`.

## Alternatives considered

- **Testcontainers:** fully isolated and gives the same setup everywhere, but it needs Docker. Revisit once Docker Desktop is installed.
- **The EF in-memory provider or SQLite:** rejected, because they don't reproduce SQL Server concurrency and constraint behavior.
