# ForgeSuite

An enterprise operations platform built with ASP.NET Core 10, EF Core, SQL Server, React, and TypeScript. It covers workflow approvals, inventory management, incident/SLA tracking, and external API access management. It starts as a modular monolith and has a planned path to microservices.

> **Status:** all four modules are built (Phases 1–4) and reviewed together at [Gate 3](docs/gates/Gate-3-All-Modules.md). Sign-in is through Keycloak with account approval by an administrator. The web app has inventory, incident and admin screens (registrations, API clients) and lists requests on the Dashboard; request forms and approvals in the browser come in Phase 6. Cross-module integration is done (Phase 5, [ADR-008](docs/adr/ADR-008-cross-module-approval-reservation.md)): an approved stock request reserves its stock in StockPilot, and a shortage becomes an IncidentHub incident. Next: the remaining screens (Phase 6).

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
| **StockPilot** | Inventory, reservations, and stock movements | Catalog; stock ledger (receipts, issues, adjustments, low stock), oversell-proof (ADR-015); transfers; reservations with expiry; Idempotency-Key on stock commands (ADR-005); web screens. [Gate 2](docs/gates/Gate-2-StockPilot.md) |
| **IncidentHub** | Incidents, SLA tracking, and escalation | Incidents with SLA deadlines, a lifecycle with If-Match, triage, comments, SLA queues and idempotent escalation up the reporting chain (ADR-017); web screens |
| **DevGate** | API keys, scopes, rate limits, and usage | API clients and keys shown once (ADR-006); the external API with the `ApiKey` scheme, scopes and per-client rate limits (ADR-018); usage reports; Admin › API clients screen |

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
| [Quality gate reports](docs/gates/) | Development team, technical reviewers |

Diagrams are written in Mermaid and render directly on GitHub.
