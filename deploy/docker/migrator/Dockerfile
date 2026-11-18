# The migrator image (ADR-019): one EF Core migration bundle per module, run in order by migrate.sh, then it exits.
# compose.yml builds it with the backend folder as the context and this folder as the extra context "scripts".

# ---- build: one bundle per DbContext ----
FROM mcr.microsoft.com/dotnet/sdk:10.0.403-noble AS build
WORKDIR /src

# dotnet-ef at the version pinned in backend/dotnet-tools.json (the same as the EF Core packages). Every step that
# needs packages mounts the NuGet cache shared with the API and gateway images (id=nuget, not part of any image),
# locked so parallel builds take turns on it (ISSUE-115).
COPY global.json Directory.Build.props Directory.Packages.props dotnet-tools.json ./
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages,sharing=locked dotnet tool restore

COPY src/BuildingBlocks/ForgeSuite.BuildingBlocks.csproj src/BuildingBlocks/
COPY src/Contracts/ForgeSuite.Contracts.csproj src/Contracts/
COPY src/Modules/Core/ForgeSuite.Modules.Core.csproj src/Modules/Core/
COPY src/Modules/FlowForge/ForgeSuite.Modules.FlowForge.csproj src/Modules/FlowForge/
COPY src/Modules/StockPilot/ForgeSuite.Modules.StockPilot.csproj src/Modules/StockPilot/
COPY src/Modules/IncidentHub/ForgeSuite.Modules.IncidentHub.csproj src/Modules/IncidentHub/
COPY src/Modules/DevGate/ForgeSuite.Modules.DevGate.csproj src/Modules/DevGate/
COPY src/ForgeSuite.Api/ForgeSuite.Api.csproj src/ForgeSuite.Api/
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages,sharing=locked dotnet restore src/ForgeSuite.Api/ForgeSuite.Api.csproj

COPY src/ src/
# Making a bundle builds the API's services to find each DbContext, and their options need a connection string to
# exist. Nothing connects at build time; at run time each bundle reads ConnectionStrings__ForgeSuite from the container.
# Framework-dependent bundles (not --self-contained): five copies of the runtime would add ~350 MB for nothing.
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages,sharing=locked export ConnectionStrings__ForgeSuite="Server=not-used-at-build-time" && \
    for module in Core:core FlowForge:flowforge StockPilot:stockpilot IncidentHub:incidenthub DevGate:devgate; do \
      project="${module%%:*}"; \
      dotnet ef migrations bundle --configuration Release \
        --project "src/Modules/$project" --startup-project src/ForgeSuite.Api \
        --context "${project}DbContext" --output "/migrator/${module##*:}" || exit 1; \
    done

# ---- runtime: the ASP.NET Core runtime (the bundles load the API's assemblies) plus a shell for migrate.sh ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0.14-noble AS runtime
WORKDIR /migrator
COPY --from=build /migrator ./
COPY --from=scripts --chmod=755 migrate.sh ./
USER $APP_UID
ENTRYPOINT ["./migrate.sh"]
