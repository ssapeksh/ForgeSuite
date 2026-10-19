# ForgeSuite

An enterprise operations platform built with ASP.NET Core 10, EF Core, SQL Server, React, and TypeScript. It covers workflow approvals, inventory management, incident/SLA tracking, and external API access management. It starts as a modular monolith and has a planned path to microservices.

> **Status:** planning and design. This repository currently holds the project documentation only. Code will follow, starting with the FlowForge module.

## Modules

| Module | Purpose |
|---|---|
| **FlowForge** | Workflow and approval lifecycle |
| **StockPilot** | Inventory, reservations, and stock movements |
| **IncidentHub** | Incidents, SLA tracking, and escalation |
| **DevGate** | API keys, scopes, rate limits, and usage |

## Documentation

| Document | Audience |
|---|---|
| [Project Scope](docs/ForgeSuite_Project_Scope.md) | Everyone (the original requirements) |
| [Overview: Non-Technical](docs/ForgeSuite_Overview_NonTechnical.md) | Business stakeholders |
| [Overview: Technical Stakeholders](docs/ForgeSuite_Overview_TechStakeholders.md) | Architects, managers, interviewers |
| [Engineering Guide](docs/ForgeSuite_Overview_TechnicalTeam.md) | Development team |
| [Implementation Plan & Diagrams](ForgeSuite_Implementation_Plan.md) | Development team |
| [Database Design & EF Core Model](docs/ForgeSuite_Database_Design.md) | Development team |

Diagrams are written in Mermaid and render directly on GitHub.
