# ForgeSuite — Backend

An ASP.NET Core 10 modular monolith. Each module owns its own SQL schema and DbContext, and module boundaries are enforced by architecture tests.

## Structure

```text
backend/
├── ForgeSuite.sln
├── global.json                    # .NET 10 SDK (10.0.100+, latest feature band)
├── Directory.Build.props          # net10.0, nullable, warnings as errors
├── Directory.Packages.props       # central package versions + transitive security pins
├── src/
│   ├── ForgeSuite.Api/            # Host: middleware, ProblemDetails, OpenAPI, health checks, CORS
│   ├── BuildingBlocks/            # PagedResult, Paging, CorrelationId middleware, AddModuleDbContext
│   └── Modules/
│       ├── FlowForge/             # Domain / Api / Infrastructure (starter code + InitialCreate migration)
│       ├── StockPilot/            # Placeholder — Phase 2
│       ├── IncidentHub/           # Placeholder — Phase 3
│       └── DevGate/               # Placeholder — Phase 4
└── tests/
    ├── FlowForge.UnitTests/       # Domain state-machine tests
    ├── ForgeSuite.IntegrationTests/  # Real API + real SQL Server (throwaway DB per run)
    └── ForgeSuite.ArchitectureTests/ # Module and layer boundary rules
```

## Prerequisites

- .NET 10 SDK (`dotnet --list-sdks`)
- SQL Server LocalDB (Windows), or another SQL Server instance (see [Using your own SQL Server](#using-your-own-sql-server))
- `dotnet-ef` 10.x (`dotnet tool update --global dotnet-ef`)
- A trusted HTTPS development certificate. Run `dotnet dev-certs https --trust` once per machine. The API redirects HTTP to HTTPS, so without a trusted certificate, browsers and PowerShell reject every call.

## Using your own SQL Server

By default the API uses LocalDB (`appsettings.Development.json`). To use another instance, such as SQL Server Express, store the connection string in User Secrets. They live in your user profile, never in the repo, and override `appsettings.Development.json`:

```powershell
cd backend/src/ForgeSuite.Api
dotnet user-secrets set "ConnectionStrings:ForgeSuite" "Server=<MACHINE>\SQLEXPRESS;Database=ForgeSuite;Trusted_Connection=True;TrustServerCertificate=True"
dotnet user-secrets list
```

`dotnet run` and `dotnet ef` both pick this up in the Development environment. An environment variable `ConnectionStrings__ForgeSuite` also works and takes precedence over User Secrets. Integration tests ignore both; they use `FORGESUITE_TEST_SQLSERVER` or LocalDB (see [Tests](#tests)).

## Run locally

Run these from the `backend/` folder:

```powershell
dotnet restore ForgeSuite.sln
dotnet build ForgeSuite.sln

# Apply each module's migrations to the "ForgeSuite" database
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet ef database update --context CoreDbContext --project src/Modules/Core --startup-project src/ForgeSuite.Api
dotnet ef database update --context FlowForgeDbContext --project src/Modules/FlowForge --startup-project src/ForgeSuite.Api

dotnet run --project src/ForgeSuite.Api
```

The API listens on `http://localhost:5181` and `https://localhost:7181`. Sample calls are in [`src/ForgeSuite.Api/ForgeSuite.Api.http`](src/ForgeSuite.Api/ForgeSuite.Api.http).

| Endpoint | Purpose |
|---|---|
| `GET /health/live` | Process is up (no dependencies checked) |
| `GET /health/ready` | Databases reachable (anonymous) |
| `GET /openapi/v1.json` | OpenAPI document (Development only) |
| `POST /api/requests` | Create a draft request (`Requester` role) |
| `GET /api/requests/{id}` | Get a request |
| `GET /api/requests?page=1&pageSize=10` | Paged list: `{ items, page, pageSize, totalCount, totalPages }` |

## Authentication (ADR-001)

Every `/api` endpoint needs a JWT bearer token; health checks and the OpenAPI document don't. Without a token the API returns `401`; with a token but the wrong role, `403`.

In development, create tokens with `dotnet user-jwts`. The first run stores a signing key in your User Secrets; the issuer and audiences are already in `appsettings.Development.json`:

```powershell
cd backend/src/ForgeSuite.Api
dotnet user-jwts create --name alice --role Requester
dotnet user-jwts create --name bob --role Approver
dotnet user-jwts list                 # existing tokens
dotnet user-jwts print <id>           # show one again
```

Send it as `Authorization: Bearer <token>` (see the `@token` variable in `ForgeSuite.Api.http`). On a user's first authenticated request, the Core module creates their `core.AppUsers` row from the token's `sub` claim; `CreatedBy` and other user columns store that row's `Id`.

Roles: `Requester`, `Approver`, `InventoryOperator`, `SupportAgent`, `Admin` (see `BuildingBlocks/Identity/Roles.cs`).

## Tests

```powershell
dotnet test ForgeSuite.sln
```

The integration tests create a uniquely named database (`ForgeSuite_Tests_<guid>`), apply the migrations, and drop the database afterwards. They sign real JWTs with a random per-run key (`TestTokens`), so they go through the same token validation as production. By default they use LocalDB. To use a different server, set `FORGESUITE_TEST_SQLSERVER` to a server-level connection string with no `Database=`. CI does this with a SQL Server service container.

## Adding a migration

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet ef migrations add <Name> --context <Module>DbContext --project src/Modules/<Module> --startup-project src/ForgeSuite.Api --output-dir Infrastructure/Persistence/Migrations
```

## Conventions

- Register a module with `services.AddControllers().Add<Module>Module()` in `Program.cs`.
- Register a module DbContext with `AddModuleDbContext<TContext>(schema)`. This keeps the module's `__EFMigrationsHistory` in its own schema.
- Errors are returned as ProblemDetails. Enums are serialized as strings. Every response carries `X-Correlation-ID`.
- A module never references another module's namespaces. The architecture tests fail the build if one does.
