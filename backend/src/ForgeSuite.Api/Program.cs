using System.Text.Json.Serialization;
using ForgeSuite.Api;
using ForgeSuite.BuildingBlocks.Http;
using ForgeSuite.BuildingBlocks.Idempotency;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.Core;
using ForgeSuite.Modules.DevGate;
using ForgeSuite.Modules.FlowForge;
using ForgeSuite.Modules.IncidentHub;
using ForgeSuite.Modules.StockPilot;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DomainExceptionHandler>(); // domain rule failures → 409/403/404/400/412/422/428
builder.Services.AddExceptionHandler<PersistenceExceptionHandler>(); // races caught at SaveChanges → 409 (ADR-004)
// v1 is the web app's contract (frontend/openapi.json). [ExternalApi] endpoints carry their own group name, so they are
// left out of it and listed only in the external document (ADR-018).
builder.Services.AddOpenApi(options => options
    .AddOperationTransformer(IdempotencyKeyDocumentation.TransformAsync)
    .AddOperationTransformer(AuthResponsesDocumentation.TransformAsync));
builder.Services.AddOpenApi(ExternalApi.DocumentName, options =>
{
    options.ShouldInclude = ExternalApiDocumentation.Includes;
    options.AddDocumentTransformer(ExternalApiDocumentation.TransformDocumentAsync)
        .AddOperationTransformer(ExternalApiDocumentation.TransformOperationAsync);
});
builder.Services.AddHealthChecks();

// The OpenAPI document reads these (minimal-API) JSON options, not MVC's below (ISSUE-032). Without them it showed
// enums as integers, while the API sends names, and every number as "integer or string". Strict number handling here
// only shapes the document (it promises numbers); controllers keep accepting numbers sent as strings.
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
});

// ADR-001: JWT bearer tokens, validated with settings from configuration (Authentication:Schemes:Bearer).
// Development points Authority at the local Keycloak realm (ADR-011): the issuer and the signing keys come
// from its discovery document. Tests set their own issuer and key. With no configuration, no token
// validates, so the API fails closed.
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        // Keep claim names exactly as issued ("sub", "role"), whichever provider issued them.
        options.MapInboundClaims = false;
        options.TokenValidationParameters.NameClaimType = ClaimNames.Subject;
        options.TokenValidationParameters.RoleClaimType = ClaimNames.Role;
    });

// ADR-012: signed in AND an Active account. [Authorize(Roles = …)] skips the default policy, so the gate is also put
// on every controller endpoint (MapControllers below); default and fallback cover anything mapped another way.
// Only [AllowAnonymous] (health, OpenAPI) and [AllowInactiveUser] (GET /api/users/me) get past it. [ExternalApi]
// controllers get the API-key gate instead (ADR-018); DevGate adds that scheme.
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.ActiveUser, ActiveUserRequirement.Policy)
    .SetDefaultPolicy(ActiveUserRequirement.Policy)
    .SetFallbackPolicy(ActiveUserRequirement.Policy);

builder.Services
    .AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
    .AddCoreModule()
    .AddFlowForgeModule()
    .AddStockPilotModule()
    .AddIncidentHubModule()
    .AddDevGateModule();

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
    // ETag must be exposed explicitly or browser code can't read it (and so can't send If-Match back, ADR-004); the same
    // goes for the marker on a replayed idempotent response (ADR-005).
    options.AddPolicy("Frontend", policy => policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod()
        .WithExposedHeaders("ETag", IdempotencyKey.ReplayedHeaderName)));

// Behind the Demo stack's gateway (ADR-020): X-Forwarded-For/Proto/Host are believed only from the networks in
// ForwardedHeaders:KnownNetworks, so links the API builds (Location) name the public origin, not http://api:8080.
// None configured (Development, tests): the middleware isn't added and the headers are ignored.
builder.Services.AddOptions<ForwardedHeadersOptions>().Configure<IConfiguration>((options, configuration) =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
    foreach (var network in configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [])
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
    foreach (var host in configuration.GetSection("ForwardedHeaders:AllowedHosts").Get<string[]>() ?? [])
        options.AllowedHosts.Add(host);
});

var app = builder.Build();

// Development or Demo only, opt-in (User Secrets or compose: Seed:DemoOrganization=true). Needs the core migration applied.
if (app.Environment.AllowsDemoData() && app.Configuration.GetValue<bool>("Seed:DemoOrganization"))
{
    await app.Services.SeedDemoOrganizationAsync();
}

// Development or Demo only, opt-in (User Secrets or compose: Seed:DemoCatalog=true). Needs the stockpilot migration applied.
if (app.Environment.AllowsDemoData() && app.Configuration.GetValue<bool>("Seed:DemoCatalog"))
{
    await app.Services.SeedDemoCatalogAsync();
}

if (app.Configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() is { Length: > 0 })
{
    app.UseForwardedHeaders();
}

app.UseCorrelationId();
app.UseExceptionHandler();
app.UseStatusCodePages();

// Testing too, so OpenApiDocumentTests can check the contract the web client's types are generated from.
if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment(HostEnvironments.Testing))
{
    app.MapOpenApi().AllowAnonymous();
}

// Off where TLS ends in front of the API (the Demo stack's gateway, ADR-019): the container itself speaks plain HTTP.
if (app.Configuration.GetValue("Https:Redirect", defaultValue: true))
{
    app.UseHttpsRedirection();
}
app.UseCors("Frontend");
app.UseExternalApiUsage(); // wraps authentication, authorization and the rate limiter: sees 403 and 429 too (P4-3)
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter(); // after authorization: external limits count per client, so the key must be known (ADR-018)

// Exactly one gate per endpoint: the active-user gate, or for [ExternalApi] the API key + per-client rate limit.
app.MapControllers().ApplyAccessGates();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") })
    .AllowAnonymous();

app.Run();

public partial class Program { }
