# The ForgeSuite API image (ADR-019). The build context is the backend folder (props files, every project):
#   docker build -f src/ForgeSuite.Api/Dockerfile -t forgesuite-api:local .      (from S:\Project\ForgeSuite\backend)
# deploy/docker/compose.yml builds it for you. Base images are pinned to exact patch versions; bump them deliberately.

# ---- build: the SDK compiles; nothing from this stage ships except the published output ----
FROM mcr.microsoft.com/dotnet/sdk:10.0.403-noble AS build
WORKDIR /src

# Project files first: the restore layer stays cached until a project file or a package version changes,
# not on every code edit. When it does change, the shared NuGet cache mount (id=nuget, never part of the image)
# means only new packages are downloaded, not all of them again. sharing=locked: compose builds the API, migrator
# and gateway images in parallel, and two restores writing one cache at once lose each other's files (ISSUE-115).
COPY global.json Directory.Build.props Directory.Packages.props ./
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
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages,sharing=locked dotnet publish src/ForgeSuite.Api/ForgeSuite.Api.csproj -c Release --no-restore -o /app -p:UseAppHost=false

# ---- runtime: the ASP.NET Core runtime only ----
# "chiseled": no shell, no package manager, a non-root user by default; "extra": keeps ICU and time-zone data.
FROM mcr.microsoft.com/dotnet/aspnet:10.0.14-noble-chiseled-extra AS runtime
WORKDIR /app
COPY --from=build /app ./

# Plain HTTP inside the container network; TLS ends in front of it (the gateway, P7-2).
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "ForgeSuite.Api.dll"]
