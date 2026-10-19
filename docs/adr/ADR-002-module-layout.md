# ADR-002: Module layout and boundary enforcement

- **Status:** Accepted
- **Date:** 2026-10-19

## Context

The scope targets four modules, and each needs Domain, Application, Infrastructure and Api layers. That would mean 16+ projects. The starter was a single `FlowForge.Api` project. Modules must not use each other's internals, so that a module can be extracted later.

## Decision

- **One class library per module** (`ForgeSuite.Modules.<Name>`) under `backend/src/Modules/<Name>/`. The layers are **folders and namespaces** inside it: `Domain/`, `Application/`, `Infrastructure/`, `Api/`.
- **One host** (`ForgeSuite.Api`) is the composition root. Each module plugs in through `IMvcBuilder.Add<Name>Module()`, which adds its controllers as an application part and registers its services.
- **BuildingBlocks** holds only small, stable, cross-cutting code: pagination, correlation IDs, DbContext registration. It never references a module.
- **Architecture tests** (`ForgeSuite.ArchitectureTests`, NetArchTest) enforce these rules:
  - a module does not depend on any other module's namespace
  - `Domain` does not depend on EF Core, ASP.NET Core, `Application`, `Infrastructure` or `Api`
  - `Application` does not depend on `Infrastructure` or `Api`
  - BuildingBlocks does not depend on modules

## Consequences

- Module boundaries are compile-time project boundaries. A module cannot reference another module unless someone adds a project reference, and the architecture tests then catch it.
- Layer rules inside a module are enforced by tests, not by the compiler. This is an accepted trade-off for fewer projects.
- A module can later be split into layer projects, or extracted into a service, without changing namespaces.

## Alternatives considered

- **Four projects per module (16+):** gives the strongest compile-time guarantees, but too much ceremony at this stage.
- **A single project with folders per module:** fewest files, but nothing stops one module from touching another's internals.

## Amendment 1 (2026-10-19): `ForgeSuite.Contracts`

Modules sometimes need information owned by another module (FlowForge needs the reporting chain owned by Core, ADR-009; FlowForge → StockPilot reservations come in Phase 5). Reading another module's tables or namespaces stays forbidden. Instead:

- **`ForgeSuite.Contracts`** (`backend/src/Contracts`) holds the **interfaces and DTOs** that modules offer each other, e.g. `IOrganizationDirectory`. The owning module implements and registers them; consumers depend only on the interface.
- Contracts **depends on nothing**: no module, no BuildingBlocks, no EF Core, no ASP.NET Core. An architecture test (`Contracts_DependOnNothingButTheBaseLibrary`) enforces this, so the project can't become a back door.
- The existing rule still holds: a module never references another module's namespace.
- BuildingBlocks stays for small *technical* utilities (pagination, correlation IDs, `ICurrentUser`, domain exceptions); business contracts don't go there.

When a module is extracted into a service, its contract becomes the API or message contract, and the in-process implementation is replaced by an HTTP or messaging client.
