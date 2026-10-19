# ADR-003: One DbContext and SQL schema per module

- **Status:** Accepted
- **Date:** 2026-10-19

## Context

All modules share one SQL Server database during development, but each module must own its data so it can be extracted later. If one DbContext held every table, migrations would become entangled and modules could join across each other's tables.

## Decision

- Each module has its own DbContext (`FlowForgeDbContext`, and later `StockPilotDbContext` and the others) with `HasDefaultSchema("<module>")`.
- Each module keeps its own migrations, under `Modules/<Name>/Infrastructure/Persistence/Migrations`, and its own `__EFMigrationsHistory` table in its schema. `AddModuleDbContext<TContext>(schema)` in BuildingBlocks configures this.
- All modules use one connection string, `ConnectionStrings:ForgeSuite`, and one database, `ForgeSuite`.
- There are **no foreign keys across schemas**. Cross-module references are plain ID columns, checked through module contracts (see [Database Design](../ForgeSuite_Database_Design.md)).

## Consequences

- Migrations are added and applied one context at a time (`--context <Module>DbContext`).
- Extracting a module means moving its schema to a new database. No other module's migrations change.
- Queries that need data from several modules must go through module contracts or read models, not SQL joins.

## Alternatives considered

- **A single DbContext:** simpler at first, but it breaks data ownership.
- **A database per module now:** the strongest isolation, but more setup and connection management than the project needs yet.
