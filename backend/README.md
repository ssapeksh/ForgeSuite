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
│   ├── BuildingBlocks/            # PagedResult, CorrelationId, AddModuleDbContext, ICurrentUser, domain exceptions
│   ├── Contracts/                 # Interfaces/DTOs modules offer each other (IOrganizationDirectory); no dependencies
│   └── Modules/
│       ├── Core/                  # Users, departments, positions, assignments (core schema; ADR-001, ADR-009)
│       ├── FlowForge/             # Requests and configurable approval flows (flowforge schema)
│       ├── StockPilot/            # Catalog, stock ledger, transfers, reservations, idempotency (stockpilot schema)
│       ├── IncidentHub/           # Incidents, SLA deadlines, escalation (incidenthub schema)
│       └── DevGate/               # API clients, keys, scopes, rate limits, usage (devgate schema)
└── tests/
    ├── Core.UnitTests/            # Org rules: cycles, primary assignment, account lifecycle
    ├── FlowForge.UnitTests/       # Request state machine, approval routing and flows
    ├── StockPilot.UnitTests/      # Stock change, transfer and reservation rules
    ├── IncidentHub.UnitTests/     # Transition table, SLA deadlines, escalation schedule
    ├── DevGate.UnitTests/         # Key format and check, lifecycle, rate-limit policies, usage
    ├── ForgeSuite.IntegrationTests/  # Real API + real SQL Server (throwaway DB per run)
    └── ForgeSuite.ArchitectureTests/ # Module and layer boundary rules
```

## Prerequisites

- .NET 10 SDK (`dotnet --list-sdks`)
- SQL Server LocalDB (Windows), or another SQL Server instance (see [Using your own SQL Server](#using-your-own-sql-server))
- `dotnet-ef` 10.x: `dotnet tool restore` in `backend/` installs the pinned version from [`dotnet-tools.json`](dotnet-tools.json) (or `dotnet tool update --global dotnet-ef`)
- Docker Desktop, only for Keycloak in development and for [the whole stack](#the-whole-stack-in-docker-adr-019)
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
dotnet ef database update --context StockPilotDbContext --project src/Modules/StockPilot --startup-project src/ForgeSuite.Api
dotnet ef database update --context IncidentHubDbContext --project src/Modules/IncidentHub --startup-project src/ForgeSuite.Api
dotnet ef database update --context DevGateDbContext --project src/Modules/DevGate --startup-project src/ForgeSuite.Api

dotnet run --project src/ForgeSuite.Api
```

The API listens on `http://localhost:5181` and `https://localhost:7181`. Browser clients must use the HTTPS address: the HTTP port redirects, and browsers refuse redirected CORS preflights (ISSUE-031). Sample calls are in [`src/ForgeSuite.Api/ForgeSuite.Api.http`](src/ForgeSuite.Api/ForgeSuite.Api.http).

| Endpoint | Purpose |
|---|---|
| `GET /health/live` | Process is up (no dependencies checked) |
| `GET /health/ready` | Databases reachable (anonymous) |
| `GET /openapi/v1.json` | OpenAPI document (Development only) |
| `POST /api/requests` | Create a draft (`Requester` role). Optional: `requestTypeCode` (GENERAL, PURCHASE, STOCK, ACCESS), `amount`, `priority` (Low/Normal/High/Urgent), `assignmentId` (default: your primary), and for `STOCK` requests `lines: [{ productId, warehouseId, quantity }]` ([ADR-008](../docs/adr/ADR-008-cross-module-approval-reservation.md)) |
| `PUT /api/requests/{id}` | Edit a draft (creator only). Needs `If-Match`. Replaces the draft as a whole, `lines` included |
| `GET /api/request-types` | The kinds of request (`code`, `name`, `requiresStock`): GENERAL, PURCHASE, STOCK (needs lines), ACCESS. Reference data from the migration (P6-2) |
| `GET /api/requests/{id}/lines` | A stock request's lines, with the product (SKU, name, unit) and warehouse as the StockPilot catalog describes them now. Same visibility as the request |
| `POST /api/requests/{id}/submit` | Submit: the first matching rule picks the approval flow (no match: the default, **one level up**); each step skips vacant positions and the creator. Same approver on two steps → one step |
| `POST /api/requests/{id}/approve` · `…/reject` | Decide the current step: any current holder of that step's position, never the creator. Body `{ "comment": "…" }`: optional on approve, **required on reject** (`400 request.comment_required`). The **final approval of a `STOCK` request reserves every line** in StockPilot first, all or nothing; when any line is short or its warehouse is closed: `409 request.stock_unavailable` with `shortages` and the `incident` it was reported as (IncidentHub, one per request while open), and the request stays pending. Walkthrough: `ForgeSuite.Api.http` steps 90–99. A reject releases any stock an earlier attempt held. Decisions on one request run one at a time ([ADR-008](../docs/adr/ADR-008-cross-module-approval-reservation.md)) |
| `GET /api/requests/{id}/history` | The request's timeline, oldest first: action, from/to status, step, actor, comment, details. Same visibility as the request |
| `GET /api/requests/awaiting-my-approval` | Paged list of requests waiting for a position you hold, longest-waiting first (`submittedAtUtc`) |
| `GET /api/requests/{id}` | Get a request you may see, including its `approvalSteps` (otherwise 404) |
| `GET /api/requests?page=1&pageSize=10&createdByMe=false&status=` | Paged list of the requests you may see: `{ items, page, pageSize, totalCount, totalPages }`. `createdByMe=true`: only your own; `status`: Draft, PendingApproval, Approved or Rejected. Requests carry names beside the ids (`createdByName`; per step `approverPositionTitle`, `decidedByName`), and history entries an `actorName`, read from Core's directory (P6-1) |
| `GET /api/users/me` | Your profile, account `status`, roles and active assignments (primary first). Works while your account isn't Active yet |
| `GET /api/org/departments` | Department tree (nested) |
| `GET /api/org/positions?departmentId=` | Positions with rank and reports-to |
| `POST/PUT /api/org/departments`, `POST /api/org/departments/{id}/deactivate`, `…/reactivate` | Manage departments (`Admin`). PUT needs `If-Match` (P6-4b); deactivate/reactivate check it when sent. Answers carry `eTag`, `createdByName`, `updatedByName` |
| `POST/PUT /api/org/positions`, `POST /api/org/positions/{id}/deactivate`, `…/reactivate` | Manage positions (`Admin`), the same way; every position in a list carries its own `eTag` |
| `GET/POST /api/org/assignments`, `POST …/{id}/end`, `POST …/{id}/make-primary` | Who holds which position (`Admin`). Each assignment comes with names (user, position, department) and who assigned it and changed it last (`createdByName`/`updatedByName`; null = the system, e.g. the demo seeder) (P6-4a). `?userId=`, `?positionId=`, `?includeEnded=true` |
| `GET /api/users?status=Pending`, `GET …/{id}` | List users (all, or one status) / one user, with `ETag` (`Admin`) |
| `POST /api/users` | Pre-provision a user by `sub` before their first login; starts Active (`Admin`) |
| `POST /api/users/{id}/approve` · `…/reject` · `…/deactivate` · `…/reactivate` | Move an account through its lifecycle (`Admin`, [ADR-012](../docs/adr/ADR-012-user-account-lifecycle.md)). Approve takes optional `{ "positionId": 12 }` (assigned in the same step); reject and deactivate need `{ "reason": "…" }` |
| `GET /api/approval-flows`, `GET …/{key}`, `GET …/{key}/versions` | Approval flows (current version; every version, newest first), each with who saved it (`createdByName`) and who changed it last (`updatedByName`; null = the system, e.g. the seeded default flow) (P6-5a) |
| `POST /api/approval-flows`, `PUT …/{key}`, `POST …/{key}/deactivate`, `POST …/{key}/reactivate` (P6-5a) | Manage flows (`Admin`). `PUT` (needs `If-Match`) adds the next version; submitted requests keep their steps. Each step is `{ name, kind }` plus its kind's one parameter: `ReportingLine` → `levelsUp`, `UpToRank` → `minRank`, `FixedPosition` → `positionId` |
| `GET /api/approval-flow-rules?includeInactive=`, `GET …/{id}` | Rules in evaluation order |
| `POST/PUT /api/approval-flow-rules`, `POST …/{id}/deactivate`, `POST …/{id}/reactivate` (P6-5b) | Manage rules (`Admin`; `PUT` needs `If-Match`): `evaluationOrder` (unique, first match wins), `flowKey`, and optional `departmentId` (includes sub-departments), `requestTypeCode`, `minAmount` (inclusive), `maxAmount` (exclusive), `priority`. Reactivate only when the rule's flow and department are active and its order is still free (409 `flow_rule.flow_inactive`, `flow_rule.department_inactive`, `flow_rule.order_taken`) |

Rule violations return ProblemDetails with a machine-readable `code`, e.g. `409 department.cycle`, `409 assignment.primary_required`, `404 position.not_found`.
Request examples: `403 request.self_approval`, `403 request.not_approver`, `409 request.not_pending`, `409 request.no_approver`, `400 request_type.unknown`.
Account examples: `403 user.not_active` (with `accountStatus`), `403 user.self_action`, `409 user.invalid_transition`, `400 user.reason_required`, `404 user.not_found`.
Flow examples: `400 flow.step_parameters`, `400 flow.position_unknown`, `409 flow.key_taken`, `409 flow.default_required`, `409 flow.in_use`, `409 flow_rule.order_taken`.

### Who sees which requests ([ADR-013](../docs/adr/ADR-013-request-visibility.md))

| You see a request if… | e.g. |
|---|---|
| you created it (drafts: only you) | alice's own drafts and requests |
| one of its steps is routed to a position you hold now (any step status) | bob, Infra Team Lead, sees what's routed to that desk, including a later step still waiting |
| you decided one of its steps | bob still sees what he approved after moving to another position |
| you're an `Admin` | everything (but approving still needs the step's position) |

Anything else answers `404 request.not_found`, exactly like an id that doesn't exist, for reads **and** for edit, submit, approve and reject. Lists, counts and pages contain only visible requests (the rule is part of the SQL query).

Amounts are in one company currency, set by `FlowForge:Currency` (default `INR`) and returned as `currency` on every request.

### Concurrency: ETag and If-Match ([ADR-004](../docs/adr/ADR-004-optimistic-concurrency.md))

Requests, flows, rules and users return an `ETag` header (and the same value as `eTag` in the body). Send it back as `If-Match`:

| Endpoint kind | `If-Match` | Without it | Stale |
|---|---|---|---|
| Edits: `PUT` a draft, a flow, a rule | **required** | `428 concurrency.if_match_required` | `412 concurrency.stale` |
| Actions: submit, approve, reject, deactivate, reactivate | optional | allowed | `412 concurrency.stale` |

Two people changing the same thing at the same moment: one wins; the other gets `409 concurrency.conflict` (or `409 conflict.duplicate` when a unique index caught it). Reload and try again.

## Authentication (ADR-001)

Every `/api` endpoint needs a JWT bearer token; health checks and the OpenAPI document don't. Without a token the API returns `401`; with a token but the wrong role, `403`.

### Account approval ([ADR-012](../docs/adr/ADR-012-user-account-lifecycle.md))

A valid token isn't enough: the caller's ForgeSuite account must also be **Active**. Anyone can register in Keycloak, so a new account starts **Pending** on its first API call, and every endpoint except `GET /api/users/me` answers `403 user.not_active` with `"accountStatus": "Pending"`. An admin then approves it (optionally with a position) or rejects it; an active account can be deactivated and reactivated.

| Account created by | Starts |
|---|---|
| First sign-in (self-registered) | Pending |
| First sign-in with the `Admin` role | Active (someone has to approve the first users) |
| `POST /api/users` or the demo seeder | Active |

Admins can't change their own status (`403 user.self_action`). Deactivating in ForgeSuite doesn't disable the Keycloak login; the person can still sign in but the API refuses them. Approvals skip positions whose holders aren't Active, as if the position were vacant.

In development, tokens come from a **local Keycloak** ([ADR-011](../docs/adr/ADR-011-keycloak-for-development.md)), which also provides sign-in, registration, email verification and forgot-password. Account emails go to **Mailpit**, a local test inbox. Both run in Docker:

```powershell
# once: create your local admin password for the Keycloak console (the file is git-ignored)
copy S:\Project\ForgeSuite\deploy\docker\.env.example S:\Project\ForgeSuite\deploy\docker\.env
notepad S:\Project\ForgeSuite\deploy\docker\.env

# start (and stop with `down`; `down -v` also forgets registered users and re-imports the realm next time)
docker compose -f S:\Project\ForgeSuite\deploy\docker\compose.dev.yml up -d
```

| URL | What |
|---|---|
| `http://localhost:8080` | Keycloak admin console (realm **forgesuite**; your `.env` credentials) |
| `http://localhost:8080/realms/forgesuite/account` | A user's own account page: change password, set up an authenticator app |
| `http://localhost:8025` | Mailpit: every email Keycloak sends (verification, password reset) |

Demo users `alice`, `bob`, `carol`, `dave`, `erin`, `frank` (Requester) and `admin` (Admin) all have the password `ForgeSuite-Demo-1` (local demo only). Get a token from the command line (dev-only client) or with the "Sign in" requests in `ForgeSuite.Api.http`:

```powershell
curl.exe -s -X POST http://localhost:8080/realms/forgesuite/protocol/openid-connect/token -d grant_type=password -d client_id=forgesuite-dev-cli -d username=alice -d password=ForgeSuite-Demo-1
```

Send the `access_token` as `Authorization: Bearer <token>`. The API trusts Keycloak through `Authority` in `appsettings.Development.json`: it downloads the realm's discovery document and signing keys, so there is no shared secret. On a user's first authenticated request, the Core module creates their `core.AppUsers` row from the token's `sub` claim (the Keycloak user id); `CreatedBy` and other user columns store that row's `Id`. Tokens made earlier with `dotnet user-jwts` are no longer accepted in Development (integration tests sign their own tokens and are unaffected).

Roles: `Requester`, `Approver`, `InventoryOperator`, `SupportAgent`, `Admin` (see `BuildingBlocks/Identity/Roles.cs`). Roles are global capabilities; **approval rights come from the organisation hierarchy** (ADR-001 amendment, ADR-009), not from the `Approver` role.

## Organisation and demo data (ADR-009)

Departments form a tree, positions report to positions, and users hold positions through assignments (several allowed, one primary). Manage them with an `Admin` token (the `admin` demo user).

For a ready-made demo organisation in Development, enable the seeder once in User Secrets and start the API. It is idempotent and runs on every start while enabled:

```powershell
cd backend/src/ForgeSuite.Api
dotnet user-secrets set "Seed:DemoOrganization" "true"
```

| Department | Position (rank) → reports to | Holder (Keycloak user) |
|---|---|---|
| IT | Head of IT (40) | dave |
| IT | IT Manager (30) → Head of IT | carol |
| IT-INFRA (child of IT) | Infra Team Lead (20) → IT Manager | bob |
| IT-INFRA | Infra Engineer (10) → Infra Team Lead | alice |
| FIN | Head of Finance (40) | erin |
| FIN | Finance Analyst (10) → Head of Finance | frank |
| OPS | Warehouse Operator (10) | grace (Keycloak role `InventoryOperator`) |
| IT-SUP (child of IT) | Support Lead (20) → IT Manager | ivan (Keycloak role `SupportAgent`) |
| IT-SUP | Support Engineer (10) → Support Lead | heidi (Keycloak role `SupportAgent`) |

Sign in as one of them through Keycloak (above). The seeder links each one to the fixed Keycloak user id from `deploy/keycloak/forgesuite-realm.json`; a row created earlier under a `dotnet user-jwts` subject (`alice`) is re-linked, keeping its id, positions and requests.

## Inventory catalog (StockPilot, Phase 2)

Products (`/api/products`, searchable and paged), warehouses (`/api/warehouses`) and reference lists (`/api/units-of-measure`, `/api/product-categories`, `/api/adjustment-reasons`). Anyone signed in can read; `Admin` and `InventoryOperator` (the `grace` demo user) can create, change (with `If-Match`) and deactivate. A product's SKU and unit of measure are fixed once created; products and warehouses are deactivated, never deleted. Each records who created it and who changed it last (`createdBy`, `updatedBy`: AppUser ids; `00000000-…` means the seeder, or a row from before Gate 2).

For demo products and warehouses in Development (LAP-001, MON-027, CHR-001, PPR-A4, CLN-001; WH-PUN, WH-MUM), enable the catalog seeder once. It is idempotent and needs the `stockpilot` migration applied:

```powershell
cd backend/src/ForgeSuite.Api
dotnet user-secrets set "Seed:DemoCatalog" "true"
```

**`grace` on an existing Keycloak volume.** Keycloak imports the realm file only into an empty volume, so a Keycloak you started before Phase 2 doesn't have `grace`. Add her (and anything else new in the realm file) without touching existing users, with your admin credentials from `deploy/docker/.env`:

```powershell
docker exec forgesuite-dev-keycloak-1 /opt/keycloak/bin/kcadm.sh config credentials --server http://localhost:8080 --realm master --user <KC_BOOTSTRAP_ADMIN_USERNAME> --password <KC_BOOTSTRAP_ADMIN_PASSWORD>
docker exec forgesuite-dev-keycloak-1 /opt/keycloak/bin/kcadm.sh create partialImport -r forgesuite -s ifResourceExists=SKIP -o -f /opt/keycloak/data/import/forgesuite-realm.json
```

The second command reports what it added (`"action": "ADDED"` for `grace`) and skips everything that already exists. Then start the API once with `Seed:DemoOrganization=true` so she gets her Warehouse Operator position.

### Stock ledger ([ADR-015](../docs/adr/ADR-015-inventory-ledger-guarded-updates.md))

`InventoryOperator` (grace) and `Admin` record stock with `POST /api/inventory/receipts`, `/issues` and `/adjustments` (direction `In`/`Out` plus a reason), each with an `Idempotency-Key` (below). An issue or adjustment out only succeeds while enough is available (on hand minus reserved); otherwise `409 stock.insufficient` says how much there is. Every change appends one line to the movement ledger with the balance right after it; nothing edits or deletes a line.

| Read | Who |
|---|---|
| `GET /api/inventory/balances?productId=&warehouseId=` | any active account |
| `GET /api/inventory/low-stock`: total available ≤ reorder threshold | any active account |
| `GET /api/inventory/movements?productId=&warehouseId=&from=&to=` | `InventoryOperator`, `Admin` |

A warehouse can't be deactivated while it holds stock; a deactivated product can still be issued, but not received.

### Transfers

`POST /api/inventory/transfers` (`InventoryOperator` or `Admin`, with an `Idempotency-Key`) moves stock between two warehouses: `productId`, `fromWarehouseId`, `toWarehouseId`, `quantity`, optional `reference` and `note`. It's instant and all-or-nothing. The source's available stock goes down and the destination's goes up in one transaction, written as two ledger lines (`TransferOut`, `TransferIn`) that carry the transfer's id. Not enough available at the source: `409 stock.insufficient`, and nothing changes anywhere. The same warehouse twice: `400 transfer.same_warehouse`. A deactivated warehouse on either side: `409 warehouse.inactive`. A discontinued product can still be moved.

| Read | Who |
|---|---|
| `GET /api/inventory/transfers?productId=&warehouseId=&from=&to=` (warehouse matches either side; newest first, paged) | `InventoryOperator`, `Admin` |
| `GET /api/inventory/transfers/{id}`: the transfer with both ledger lines | `InventoryOperator`, `Admin` |

### Reservations

A reservation holds stock for someone: it stays on hand but can't be issued, transferred or reserved again. `InventoryOperator` or `Admin`, each with an `Idempotency-Key`:

| Request | Effect |
|---|---|
| `POST /api/inventory/reservations` (`productId`, `warehouseId`, `quantity`, optional `reference`, `note`, `expiresAtUtc`) | reserved goes up, available goes down; `409 stock.insufficient` when not enough is available. `expiresAtUtc` must be in the future and at most 90 days ahead; leave it out to hold until released or consumed |
| `POST /api/inventory/reservations/{id}/release` | gives the stock back to available (allowed even past its expiry time) |
| `POST /api/inventory/reservations/{id}/consume` | takes the whole reservation out of stock (on hand and reserved both go down); refused past its expiry time (`409 reservation.expired`) |

A reservation ends exactly once: a second release or consume, or one that lost a race, gets `409 reservation.not_active`. Each step is a ledger line (`Reserve`, `Release`, `Consume`). Operators and admins can read them: `GET /api/inventory/reservations?productId=&warehouseId=&status=&sourceId=` and `GET /api/inventory/reservations/{id}` (with its movements). A reservation made for an approved stock request shows `sourceType` (`flowforge.request`), `sourceId` (the request) and `sourceLine`, has no expiry, and is consumed or released here like any other ([ADR-008](../docs/adr/ADR-008-cross-module-approval-reservation.md)). A reservation past its `expiresAtUtc` is ended by the expiry job within about a minute (an `Expire` line), and its stock becomes available again.

### Background jobs ([ADR-016](../docs/adr/ADR-016-background-jobs-in-process.md))

Two jobs run inside the API, once at start and then on a timer. **Both write to whatever database the API uses, including your SQLEXPRESS in Development.**

| Job | What it writes | Settings (defaults) |
|---|---|---|
| Reservation expiry | ends Active reservations past their expiry, gives the stock back | `StockPilot:ReservationExpiry`: `Enabled` (true), `Interval` (00:01:00), `BatchSize` (100) |
| Idempotency purge | deletes `Idempotency-Key` records older than 24 h | `StockPilot:IdempotencyPurge`: `Enabled` (true), `Interval` (00:15:00), `BatchSize` (1000) |

To switch one off locally: `dotnet user-secrets set "StockPilot:ReservationExpiry:Enabled" "false"` in `backend\src\ForgeSuite.Api`. Integration tests switch both off and run them explicitly.

### Idempotency-Key ([ADR-005](../docs/adr/ADR-005-idempotency-key.md))

The three stock commands require an `Idempotency-Key` header: a new unique value (a UUID is the usual choice) per user action, reused only when **retrying** that action. A key is remembered for 24 hours, per user and per operation:

| Request with a key that was already used | Response |
|---|---|
| the same request again (a retry) | the first response again (same status, body and `Location`), plus `Idempotent-Replayed: true`; nothing changes |
| a different request | `422 idempotency.key_reused` |
| while the first is still running | waits for it, then one of the above |

No key, or one that isn't 1–100 printable ASCII characters without spaces: `400 idempotency.key_required` / `idempotency.key_invalid`. Only successes are remembered: after a `409 stock.insufficient`, the same key can be retried once stock has arrived. Requests 46–48 in `ForgeSuite.Api.http` show the replay and both errors.

## Incidents (IncidentHub, Phase 3, [ADR-017](../docs/adr/ADR-017-incident-lifecycle-and-sla.md))

Anyone signed in can **report** an incident (`POST /api/incidents`: title, description, `categoryId`, optional `priority` P1Critical…P4Low, default P3Medium). It gets a number from a SQL sequence (`INC-1001`, …) and two SLA deadlines copied from the policy that applies at that moment (24/7, UTC): the category's own policy for that priority if there is one, else the priority's default.

Other modules report too ([ADR-008](../docs/adr/ADR-008-cross-module-approval-reservation.md)): a stock shortage that blocks a request's final approval becomes an Inventory incident reported by the approver, with `sourceModule` `flowforge.request` and `sourceReference` the request's id. While it isn't Closed, the same shortage again adds a comment instead of a new incident.

| Priority | Respond within | Resolve within |
|---|---|---|
| P1Critical | 15 min | 4 h |
| P2High | 30 min (Security: 15 min) | 8 h (Security: 4 h) |
| P3Medium | 4 h | 3 days |
| P4Low | 1 day | 5 days |

Reporters see their own incidents, assignees theirs, `SupportAgent` and `Admin` see all; anyone else gets 404. `GET /api/incidents` filters by `status`, `priority`, `categoryId`, `assigneeId`, `unassigned`, `reportedByMe`, `assignedToMe`, `open` (not Resolved or Closed; P6-3) and `overdue`; `GET /api/incidents/{id}/history` is the status timeline. `GET /api/incidents/assignees` (support and admins) lists the support team: the members of the `IT-SUP` department and below (setting `IncidentHub:SupportDepartmentCode`). Reference lists: `/api/incident-categories`, `/api/sla-policies`, `/api/escalation-levels`.

**Lifecycle** (P3-1b): `POST /api/incidents/{id}/…`, each with `If-Match` (428 without, 412 stale):

| Action | Who | From → to |
|---|---|---|
| `assign` `{ assigneeId }` | SupportAgent, Admin; assignee must be in the support team | New/Assigned/InProgress → Assigned (the first one meets the response target) |
| `start` | the assignee, Admin | Assigned → InProgress |
| `resolve` `{ note }` | the assignee, Admin | InProgress → Resolved |
| `reopen` `{ note }` | the reporter, SupportAgent, Admin | Resolved → InProgress (deadline unchanged) |
| `close` | the reporter, SupportAgent, Admin | Resolved → Closed |
| `triage` `{ priority, categoryId, note }` | SupportAgent, Admin, while open | deadlines recalculated from the report time |

Anything else is `409 incident.invalid_transition`. Comments: `POST /api/incidents/{id}/comments` `{ body }` (anyone who can see it, not once Closed, no If-Match) and `GET …/comments`; assignee changes: `GET …/assignments`.

**SLA queues and escalation** (P3-2, ADR-017 §7): `GET /api/incidents/sla/overdue` and `/sla/approaching?withinMinutes=60`. A background job (every minute; `IncidentHub:SlaEscalation:Enabled=false` to switch it off; **it writes to your database in Development**) records escalation stages at 80 % (Warning), 100 % (Breached) and 150 % (Critical) of each SLA target, up the assignee's reporting chain: stage 1 the assignee's position, then one and two filled positions above (Heidi → Ivan → Carol). Each stage is recorded once (unique index), even with several API instances. Whoever holds a position an incident was escalated to can see it: `GET /api/incidents/escalated-to-me`. `GET /api/incidents/{id}/escalations` lists the records; support can escalate by hand: `POST /api/incidents/{id}/escalate` `{ reason }`.

**Demo support team:** `heidi` (Support Engineer) and `ivan` (Support Lead), both with the `SupportAgent` role, in department IT-SUP. On a Keycloak volume that predates them, add them with the same two `kcadm.sh` commands as `grace` (Inventory catalog, above); then start the API once with `Seed:DemoOrganization=true` for their positions.

## API clients and keys (DevGate, Phase 4, [ADR-006](../docs/adr/ADR-006-api-key-format-and-storage.md))

For external applications, not people (people sign in with Keycloak). **Admins only.**

| Endpoint | Purpose |
|---|---|
| `POST /api/clients` | Register a client `{ name, description, ownerUserId, contactEmail, planId? }` (default plan Free) |
| `GET /api/clients`, `GET /api/clients/{id}` | List / read (scopes, plan, owner name, ETag) |
| `PUT /api/clients/{id}` | Edit (If-Match) · `POST …/deactivate`, `…/reactivate` |
| `PUT /api/clients/{id}/scopes` | Exactly these scopes `{ scopes: ["stock.read", …] }` (If-Match) |
| `PUT /api/clients/{id}/plan` | Change plan `{ planId }` (If-Match): the old one ends now |
| `POST /api/clients/{id}/keys` | **Issue a key: the response is the only time it is shown** (`Cache-Control: no-store`). `{ expiresAtUtc? }` (default 365 days, at most 730) |
| `GET /api/clients/{id}/keys` | Keys by id and hint (`fsk_7GqK2mXv9TbA_…wxyz`) with status Active / Retiring / Expired / Revoked |
| `POST /api/clients/{id}/keys/{keyId}/revoke` | Stop a key now `{ reason? }` |
| `POST /api/clients/{id}/keys/{keyId}/rotate` | New key; the old one keeps working `graceHours` (default 24, at most 168) |
| `GET /api/clients/{id}/audit` | Every admin action on the client and its keys, with actor and correlation id |
| `GET /api/scopes`, `GET /api/plans` | The scope catalogue; plans with their rate limits |

Keys are stored as HMAC-SHA256 with a **pepper**, `DevGate:KeyPepper` (at least 32 characters). Outside Development the API won't start without one. In Development a development-only pepper is used and the API logs a warning; set your own once (keys issued before the change stop working):

```powershell
cd backend/src/ForgeSuite.Api
dotnet user-secrets set "DevGate:KeyPepper" "<a long random string, at least 32 characters>"
```

## The external API (DevGate, P4-2, [ADR-018](../docs/adr/ADR-018-external-api-authentication-and-rate-limits.md))

Applications call `/external/v1/…` with their key in the **`X-Api-Key` header** (never in the URL: `400 api_key.in_query`). A person's token doesn't open these endpoints, and a key doesn't open `/api`. Steps 83–87 in `ForgeSuite.Api.http`.

| Endpoint | Scope | Returns |
|---|---|---|
| `GET /external/v1/whoami` | none | The client, the key's id and hint, its scopes, plan and rate limit |
| `GET /external/v1/stock/balances?sku=&warehouse=&page=&pageSize=` | `stock.read` | Available stock by SKU and warehouse code; active products in active warehouses |
| `GET /external/v1/usage` | `usage.read` | This client's month against its quota, and the last 30 days by day |

| Answer | When |
|---|---|
| `401 api_key.invalid` + `WWW-Authenticate: ApiKey` | No key, or one that is malformed, unknown, wrong, revoked, expired (a rotated key after its grace period) or whose client is deactivated. Always the same answer; the API log says which (`API key refused: Revoked (key id …)`), never the secret |
| `403 scope.missing` + `requiredScopes` | The client lacks the endpoint's scope |
| `429 rate_limit.exceeded` + `Retry-After` (seconds) | Over the client's plan: Free 60/min (fixed window), Standard 600/min (sliding, 10 s segments), Enterprise 3000/min (token bucket, 50/s). All of a client's keys share one counter |

Each key is looked up on every call, so a revoke, a deactivation or a scope change applies to the next request. Counters are kept in memory **per API instance** and reset on restart. `lastUsedAtUtc` is updated at most once a minute per key. The document for partners: `/openapi/external.json` (Development).

**Usage** (P4-3, ADR-018 §Usage): every external call with an accepted key is recorded (route template, status, duration; never the URL), including 403 and 429; a 429 counts 0 units. Records are buffered and written in batches every 2 s, so they appear a moment after the call. Admins: `GET /api/clients/{id}/usage?fromUtc=&toUtc=` (by UTC day, top routes, month against the quota; default 30 days, at most 90), and `GET /api/usage` for this UTC month across every client (P6-3, the admin Dashboard: totals, and one row per client with its plan and share of the quota, idle clients included, highest share first and unlimited plans last). Records older than 90 days are deleted hourly (`DevGate:UsageRetentionDays`). **In Development both write to your database**; switch them off with `DevGate:UsageWriter:Enabled=false` (usage then stays in memory and is lost at shutdown) and `DevGate:UsagePurge:Enabled=false`.

## The whole stack in Docker ([ADR-019](../docs/adr/ADR-019-containers-migrations-demo-environment.md), [ADR-020](../docs/adr/ADR-020-gateway-one-origin-security-headers.md))

The web app, the API, Keycloak, SQL Server, Mailpit and a migrator in containers, with demo data, behind one HTTPS address, in one command. It's separate from your development setup (its own Compose project, volumes and ports), so it runs beside `compose.dev.yml` and your SQL Server Express.

```powershell
# once: add SQL_SA_PASSWORD, SQL_APP_PASSWORD, DEVGATE_KEY_PEPPER and GATEWAY_CERT_PASSWORD to your git-ignored .env
# (rules in .env.example), then export your trusted development certificate for the gateway with that password
notepad S:\Project\ForgeSuite\deploy\docker\.env
dotnet dev-certs https -ep S:\Project\ForgeSuite\deploy\docker\certs\gateway.pfx -p <your GATEWAY_CERT_PASSWORD>

# build the images and start everything (the first build downloads ~3.5 GB of base images and npm packages)
docker compose -f S:\Project\ForgeSuite\deploy\docker\compose.yml up -d --build

# ready? (every module's database reachable, through the gateway)
curl.exe https://localhost:8443/health/ready
```

Then open **https://localhost:8443** and sign in as alice (`ForgeSuite-Demo-1`).

| Path on `https://localhost:8443` | Is | Notes |
|---|---|---|
| `/` | the web app (nginx) | Built with the API on the same origin; client-side routes (`/requests/42`) work as direct links |
| `/api`, `/external`, `/health` | the API | `ASPNETCORE_ENVIRONMENT=Demo`: production settings (no OpenAPI pages, JSON logs, a real pepper) plus the demo seeders. `/external` is limited to 120 calls a minute per IP at the gateway |
| `/auth` | Keycloak | Same realm and demo users as in development; issuer `https://localhost:8443/auth/realms/forgesuite`; admin console `/auth/admin` |
| `/gateway/health` | the gateway itself | |

`http://localhost:8000` redirects to `https://localhost:8443`. Also on localhost: Mailpit `http://localhost:8125` (account emails) and SQL Server `localhost,14333` (`sa` / your `SQL_SA_PASSWORD`; the API itself uses the `forgesuite_app` login, data only). The API and Keycloak have no ports of their own any more.

Start order: `sqlserver` (healthy) → `db-init` (database + app login) → `migrator` (every module's migration bundle) → `api`; `keycloak`, `web`, `mailpit` beside it; `gateway` last. If a migration fails, the API doesn't start: `docker compose -f … logs migrator`.

**Changing `SQL_SA_PASSWORD` later needs a reset** (`down -v`): SQL Server sets the `sa` password only when its data volume is created. `SQL_APP_PASSWORD` can change at any time (`db-init` updates the login on every start).

A token for the stack, e.g. alice (from any folder):
```powershell
$t = (Invoke-RestMethod -Method Post https://localhost:8443/auth/realms/forgesuite/protocol/openid-connect/token -Body @{ grant_type = "password"; client_id = "forgesuite-dev-cli"; username = "alice"; password = "ForgeSuite-Demo-1" }).access_token
Invoke-RestMethod https://localhost:8443/api/users/me -Headers @{ Authorization = "Bearer $t" }
```

| Task | Command (any folder) |
|---|---|
| Follow the logs (one JSON object per line, with `CorrelationId`) | `docker compose -f S:\Project\ForgeSuite\deploy\docker\compose.yml logs -f gateway api` |
| Stop, keeping the data | `docker compose -f S:\Project\ForgeSuite\deploy\docker\compose.yml down` |
| **Start over** (empty database, fresh realm import, demo data again) | `docker compose -f S:\Project\ForgeSuite\deploy\docker\compose.yml down -v` |
| Rebuild after code changes | `… up -d --build` (only changed layers rebuild) |

The images use .NET 10.0.14, node 24.22.1 (build only), nginx-unprivileged 1.31.7 and SQL Server 2022 CU27, pinned in the Dockerfiles and `compose.yml`. `dotnet-ef` is pinned in [`dotnet-tools.json`](dotnet-tools.json) (`dotnet tool restore` in `backend/` gives you the same version).

## Tests

```powershell
dotnet test ForgeSuite.sln
```

The integration tests create a uniquely named database (`ForgeSuite_Tests_<guid>`), apply the migrations, and drop the database afterwards. They sign real JWTs with a random per-run key (`TestTokens`), so they go through the same token validation as production. `CreateClientAs` also pre-creates an Active account, so the active-user gate lets it in; `CreatePendingClientAs` starts like a fresh registration (Pending). By default they use LocalDB. To use a different server, set `FORGESUITE_TEST_SQLSERVER` to a server-level connection string with no `Database=`. CI does this with a SQL Server service container.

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
