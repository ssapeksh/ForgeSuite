# ForgeSuite

An enterprise operations platform built with ASP.NET Core 10, EF Core, SQL Server, React, and TypeScript. It covers workflow approvals, inventory management, incident/SLA tracking, and external API access management. It starts as a modular monolith and has a planned path to microservices.

> **Status:** Phase 1 (FlowForge) complete; UI phase in progress. Keycloak sign-in, account approval and request visibility are in the API, and the web app has its shell (Home, sign-in, Dashboard). StockPilot (Phase 2) has its catalog; IncidentHub and DevGate are placeholders.

## Repository layout

```text
ForgeSuite/
├── backend/     # ASP.NET Core 10 solution: API host, modules, building blocks, tests
├── frontend/    # React + TypeScript web app (forgesuite-web)
├── docs/        # Scope, overviews, implementation plan, database design, ADRs
└── .github/     # CI workflow
```

## Modules

| Module | Purpose | Status |
|---|---|---|
| **Core** | Users, departments (tree), positions (reporting lines) and assignments; the current user and organisation directory for other modules (ADR-001, ADR-009) | JWT authentication, user provisioning, org structure with admin endpoints and demo seeder |
| **FlowForge** | Workflow and approval lifecycle | Requests with configurable, hierarchy-based approval flows, optimistic concurrency, history and object-level visibility |
| **StockPilot** | Inventory, reservations, and stock movements | Catalog (products, warehouses, reference data); stock ledger: receipts, issues, adjustments, balances, low stock, oversell-proof (ADR-015). Idempotency, transfers and reservations next |
| **IncidentHub** | Incidents, SLA tracking, and escalation | Placeholder |
| **DevGate** | API keys, scopes, rate limits, and usage | Placeholder |

## Getting started

See [backend/README.md](backend/README.md) for prerequisites, running the API, migrations, and tests, and [frontend/README.md](frontend/README.md) for the web app.

## Documentation

| Document | Audience |
|---|---|
| [Project Scope](docs/ForgeSuite_Project_Scope.md) | Everyone (the original requirements) |
| [Overview: Non-Technical](docs/ForgeSuite_Overview_NonTechnical.md) | Business stakeholders |
| [Overview: Technical Stakeholders](docs/ForgeSuite_Overview_TechStakeholders.md) | Architects, managers, interviewers |
| [Engineering Guide](docs/ForgeSuite_Overview_TechnicalTeam.md) | Development team |
| [Implementation Plan & Diagrams](docs/ForgeSuite_Implementation_Plan.md) | Development team |
| [Database Design & EF Core Model](docs/ForgeSuite_Database_Design.md) | Development team |
| [Engineering Approach, Principles & Standards](docs/ForgeSuite_Engineering_Approach.md) | Development team, technical reviewers |
| [Architecture Decision Records](docs/adr/README.md) | Development team |

Diagrams are written in Mermaid and render directly on GitHub.
