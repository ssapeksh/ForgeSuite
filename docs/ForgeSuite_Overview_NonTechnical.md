# ForgeSuite — Project Overview

*For business stakeholders, managers, and anyone who wants to understand what ForgeSuite is without the technical detail.*

---

## What is ForgeSuite?

ForgeSuite is a single online application that brings together four everyday business activities that companies often handle with separate tools, spreadsheets, or emails:

| Area | What it helps with | Everyday example |
|---|---|---|
| **FlowForge** — Approvals | Submitting requests and getting them approved or rejected | An employee asks to buy new equipment; a manager approves it |
| **StockPilot** — Inventory | Tracking how much stock is in each warehouse | Knowing there are 40 laptops in the Pune warehouse and 12 are already promised to orders |
| **IncidentHub** — Issue tracking | Logging problems and making sure they are fixed on time | A delivery system goes down; the issue is assigned, tracked, and escalated if it isn't fixed within 4 hours |
| **DevGate** — Partner access | Controlling which outside partners can connect to our data and how much they use | A logistics partner gets a secure key to check stock levels, with a daily limit |

---

## Goals of the project

1. **One place for operations.** Replace scattered emails and spreadsheets with one consistent system.
2. **Clear rules.** A request can't be approved before it's submitted, and stock can't be promised twice. The system enforces these rules automatically.
3. **Accountability.** Every approval, stock movement, and issue update records who did it and when.
4. **Meet deadlines.** Problems are tracked against agreed response times and escalated automatically when they're at risk.
5. **Safe partner access.** Outside partners get controlled, limited, revocable access.
6. **Showcase quality.** The project is also a portfolio piece that demonstrates professional software practices.

---

## Who is it for?

| User | How they use ForgeSuite |
|---|---|
| **Employees** | Raise requests and follow their progress |
| **Managers / Approvers** | Review and approve or reject requests |
| **Warehouse and operations staff** | Receive, move, and reserve stock |
| **Support and operations teams** | Log, assign, and resolve incidents |
| **Administrators** | Manage partner access and review usage |
| **External partners** | Connect securely to selected information |
| **Recruiters and interviewers** | Review the project as evidence of skills |

---

## What is included (current scope)

- **Approvals:** create, edit, submit, approve, and reject requests, with full history.
- **Inventory:** products, warehouses, stock levels, transfers between warehouses, reservations, and low-stock alerts.
- **Incidents:** log, assign, and track issues, with automatic deadline tracking and escalation.
- **Partner access:** issue, cancel, and replace access keys, set usage limits, and view usage reports.
- **A web interface** covering all four areas, plus a summary dashboard.

---

## Plan and timeline

| Period | Focus |
|---|---|
| Week 1–2 | Approvals (FlowForge) |
| Week 3–4 | Inventory (StockPilot) |
| Week 5–6 | Incidents (IncidentHub) and Partner access (DevGate) |
| Week 6 | Connecting the areas together |
| Week 7 | Web interface |
| Week 8 | Packaging, documentation, and demo |

Example of the areas working together: when a manager approves a request for equipment, the stock is reserved automatically. If there isn't enough stock, an issue is logged for the operations team.

---

## Future scope

- Multi-step approvals (for example, manager first and then finance).
- Delegating approvals while someone is on leave.
- Resubmitting a rejected request after changes.
- Business-hours deadlines for incidents (currently counted 24/7).
- Email or chat notifications.
- Splitting each area into its own independent service as usage grows.
- Hosting in the cloud.

---

## Current limitations

- **It's in early development.** Only the starting version of the Approvals area exists today, and it hasn't been fully tested yet.
- **It isn't ready for real business use.** It's a demonstration and portfolio project, not a live production system.
- **There's no real company data.** Only sample demonstration data is used.
- **Approvals are single-step** in the first version.
- **There are no notifications yet.** Users have to check the application for updates.
- **The 8-week plan is a target.** Some features may take longer.
