# The gateway image (ADR-020). Build context: the backend folder (props files); compose.yml builds it.
# Same pinned bases and shared, locked NuGet cache mount as the API image (ADR-019, ISSUE-115).

FROM mcr.microsoft.com/dotnet/sdk:10.0.403-noble AS build
WORKDIR /src

COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/ForgeSuite.Gateway/ForgeSuite.Gateway.csproj src/ForgeSuite.Gateway/
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages,sharing=locked dotnet restore src/ForgeSuite.Gateway/ForgeSuite.Gateway.csproj

COPY src/ForgeSuite.Gateway/ src/ForgeSuite.Gateway/
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages,sharing=locked dotnet publish src/ForgeSuite.Gateway/ForgeSuite.Gateway.csproj -c Release --no-restore -o /app -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0.14-noble-chiseled-extra AS runtime
WORKDIR /app
COPY --from=build /app ./

# 8080: plain HTTP, only to redirect to HTTPS. 8443: HTTPS, with the certificate compose mounts at /https.
ENV ASPNETCORE_HTTP_PORTS=8080 ASPNETCORE_HTTPS_PORTS=8443
EXPOSE 8080 8443
USER $APP_UID
ENTRYPOINT ["dotnet", "ForgeSuite.Gateway.dll"]
