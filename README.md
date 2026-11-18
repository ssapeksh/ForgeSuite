# ForgeSuite

An enterprise operations platform built with **ASP.NET Core 10, EF Core, SQL Server, React 19 and TypeScript**, as a modular monolith. Four business modules share one organisation model and one sign-in:

- **FlowForge:** requests and configurable, hierarchy-based approvals;
- **StockPilot:** inventory with an oversell-proof ledger;
- **IncidentHub:** incidents with SLA deadlines and escalation;
- **DevGate:** API keys, scopes and rate limits for partners.

The whole stack runs from one Docker Compose command, behind a gateway, with demo data.

![Request detail: an approved stock request with its reserved lines and history](docs/screenshots/05-request-detail.png)

## Try it (about 10 minutes the first time)

Needs Docker Desktop (about 4 GB of RAM for the stack) and the .NET 10 SDK (only to export a development certificate).

```powershell
git clone <this repository> ForgeSuite
cd ForgeSuite

# 1. Secrets for the local stack (git-ignored): copy the template and choose the passwords and the pepper (rules inside)
copy deploy\docker\.env.example deploy\docker\.env
notepad deploy\docker\.env

# 2. HTTPS for https://localhost:8443: export your trusted ASP.NET development certificate
dotnet dev-certs https --trust
dotnet dev-certs https -ep deploy\docker\certs\gateway.pfx -p <the GATEWAY_CERT_PASSWORD you chose>

# 3. Build and start everything (SQL Server, Keycloak, Mailpit, migrations, API, web app, gateway)
docker compose -f deploy\docker\compose.yml up -d --build
```

Open **https://localhost:8443** and sign in. Every demo person's password is `ForgeSuite-Demo-1`:

| Person | Is | Try |
|---|---|---|
| `alice` | Infra Engineer | Raise a request (try *Stock* with a line), report an incident |
| `bob` | Infra Team Lead, alice's manager | Requests › *Waiting for me* → approve or reject |
| `erin` | Head of Finance | Second step of large purchases (once a rule routes them there) |
| `grace` | Warehouse Operator | Inventory › Stock: receive, issue, adjust, transfer, reserve |
| `ivan`, `heidi` | Support Lead, Support Engineer | Incidents: triage, assign, work, resolve; SLA queues |
| `admin` | Administrator | Admin: registrations, users, organisation, approval flows, API clients |

Also on localhost: **Mailpit** at http://localhost:8125 (account emails; try *Register* on the home page), and **Keycloak's admin console** at https://localhost:8443/auth/admin. Stop with `docker compose -f deploy\docker\compose.yml down`; add `-v` to start over with fresh demo data. Details: [backend/README.md › The whole stack in Docker](backend/README.md#the-whole-stack-in-docker-adr-019-adr-020).

A guided ten-minute tour: [docs/DEMO.md](docs/DEMO.md).

## Architecture

```mermaid
flowchart LR
    B["Browser<br/>React + TypeScript"] -- "https://localhost:8443" --> G
    P["Partner system"] -- "X-Api-Key" --> G
    G["Gateway (YARP)<br/>TLS · CSP · per-IP limits"] -- "/" --> W["Web app<br/>nginx"]
    G -- "/auth" --> K["Keycloak<br/>sign-in, registration"]
    G -- "/api · /external" --> A

    subgraph A["ForgeSuite.Api · one process, modular monolith"]
        direction TB
        CORE["Core<br/>users · departments · positions"]
        FF["FlowForge<br/>requests · approval flows"]
        SP["StockPilot<br/>ledger · reservations"]
        IH["IncidentHub<br/>SLA · escalation"]
        DG["DevGate<br/>keys · scopes · usage"]
        FF -- "contract: reserve stock" --> SP
        FF -- "contract: report shortage" --> IH
        FF & IH -- "contract: organisation" --> CORE
    end

    A -- "one schema per module,<br/>least-privilege login" --> S[("SQL Server")]
    K -- "account emails" --> M["Mailpit"]
```

- **Modules talk through contracts, never each other's tables** (`ForgeSuite.Contracts`; architecture tests fail the build otherwise), so any of them can later become its own service behind the same gateway ([ADR-002](docs/adr/ADR-002-module-layout.md), [ADR-008](docs/adr/ADR-008-cross-module-approval-reservation.md)).
- **Correctness under concurrency**:
  - row versions with `ETag`/`If-Match` (412/428/409);
  - an `Idempotency-Key` on stock commands;
  - guarded atomic updates, so stock can't go negative;
  - application locks where write skew could corrupt the organisation tree.
- **Security**:
  - Keycloak (OIDC + PKCE) with account approval by an admin;
  - authorization from the organisation chart, not from roles;
  - object-level visibility;
  - API keys stored as HMAC with a pepper and shown once;
  - a strict Content-Security-Policy and HSTS at the gateway.

All decisions with their alternatives: [docs/adr](docs/adr/README.md) (21 ADRs).

## What it looks like

| | |
|---|---|
| ![Dashboard](docs/screenshots/03-dashboard-admin.png) **Dashboard** with tiles per role | ![Requests](docs/screenshots/04-requests.png) **Requests** with views and status in the address |
| ![New stock request](docs/screenshots/06-new-stock-request.png) **A stock request** with an availability hint | ![Stock](docs/screenshots/07-stock.png) **Stock** with low-stock alerts and the commands |
| ![Incident](docs/screenshots/08-incident.png) **An incident** with its SLA and one timeline | ![Organisation](docs/screenshots/09-organisation.png) **Organisation**: departments, positions, holders |
| ![Approval flow](docs/screenshots/10-approval-flow.png) **Approval flows**, versioned | ![API client usage](docs/screenshots/11-api-client-usage.png) **API client usage** against the plan's quota |

The screenshots are generated from a fresh stack by `npm run screenshots` in `e2e/`.

## Quality

| Check | What | Where |
|---|---|---|
| Backend | 682 tests: unit, integration against a real SQL Server (throwaway databases), architecture rules, gateway | `backend/tests`, CI job *backend* |
| Frontend | 185 component tests (Vitest, Testing Library, MSW) with axe accessibility checks; lint, types, a contract check against the API's OpenAPI document | `frontend/src`, CI job *frontend* |
| End-to-end | 30 Playwright journeys against the Docker stack: sign-in through Keycloak, every module's transactions, registration by email, WCAG A/AA in a real browser | `e2e/`, CI job *e2e* |
| Everything at once | One summary of all of the above | `powershell -File e2e\run-all.ps1` |

Reviews at each milestone, with evidence and known gaps: [docs/gates](docs/gates/).

## Repository layout

```text
ForgeSuite/
├── backend/     ASP.NET Core 10: API host, gateway, modules, building blocks, contracts, tests
├── frontend/    React 19 + TypeScript web app (Vite, MUI, TanStack Query), its image (nginx)
├── e2e/         Playwright end-to-end tests, screenshots, run-all.ps1
├── deploy/      Docker Compose (development and the full stack), Keycloak realm, SQL setup, migrator
├── docs/        Scope, overviews, plans, database design, ADRs, gate reviews, demo script, screenshots
└── .github/     CI: backend, frontend, end-to-end with the Docker stack
```

## Developing

- Backend (local API against your SQL Server, migrations, tests): [backend/README.md](backend/README.md)
- Web app (Vite dev server, scripts, conventions): [frontend/README.md](frontend/README.md)
- End-to-end tests: [e2e/README.md](e2e/README.md)

## Status and limits

All planned phases are done: the four modules, cross-module integration, the web app, and delivery (containers, gateway, CI, end-to-end tests). See [the Phase 7 review](docs/gates/Phase-7-Delivery.md).

**It is a portfolio project, not a production deployment.** The stack uses:
- a development certificate;
- Keycloak in development mode;
- SQL Server Developer edition;
- secrets in a local file.

Before real data it needs, as a minimum:
- a backend-for-frontend so tokens leave the browser ([ADR-014](docs/adr/ADR-014-spa-authentication-and-tokens.md));
- production Keycloak;
- real certificates and a secret store;
- backups and a schema rollback strategy.

The review lists them all.

## Documentation

| Document | For |
|---|---|
| [Project Scope](docs/ForgeSuite_Project_Scope.md) | Everyone: the original requirements |
| [Overview: Non-Technical](docs/ForgeSuite_Overview_NonTechnical.md) | Business stakeholders |
| [Overview: Technical Stakeholders](docs/ForgeSuite_Overview_TechStakeholders.md) | Architects, managers, interviewers |
| [Engineering Guide](docs/ForgeSuite_Overview_TechnicalTeam.md) | Developers |
| [Implementation Plan & Diagrams](docs/ForgeSuite_Implementation_Plan.md) | Developers |
| [Database Design & EF Core Model](docs/ForgeSuite_Database_Design.md) | Developers |
| [Engineering Approach](docs/ForgeSuite_Engineering_Approach.md) | Developers, reviewers |
| [Architecture Decision Records](docs/adr/README.md) | Developers, reviewers |
| [Gate and phase reviews](docs/gates/) | Reviewers |
| [Demo script](docs/DEMO.md) | Anyone showing it |

Diagrams are Mermaid and render on GitHub.
