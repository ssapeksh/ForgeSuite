using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.RateLimiting;

namespace ForgeSuite.BuildingBlocks.Identity;

/// <summary>
/// The external API (ADR-018): what applications call with an API key instead of a person's token. Every module may
/// own external endpoints (marked <see cref="ExternalApiAttribute"/>, under <c>/external/v1</c>); DevGate supplies the
/// key authentication, the scope check's data and the per-client rate limits, the way Core supplies the active-user gate.
/// </summary>
public static class ExternalApi
{
    /// <summary>The authentication scheme for API keys, beside JWT bearer for people.</summary>
    public const string Scheme = "ApiKey";

    /// <summary>The only place a key is accepted (ADR-006: never a query string).</summary>
    public const string HeaderName = "X-Api-Key";

    /// <summary>External endpoints are described in their own OpenAPI document, not the web app's (decision 7a).</summary>
    public const string DocumentName = "external";

    /// <summary>The rate-limiter policy every external endpoint uses; DevGate registers it (per client, ADR-018).</summary>
    public const string RateLimitPolicy = "external-client";

    public const string RoutePrefix = "external/v1";

    /// <summary>
    /// Authenticated with an API key, and only with one: the policy names its scheme, so a bearer token on an external
    /// endpoint authenticates nothing (and an API key on an /api endpoint is never even looked at).
    /// </summary>
    public static AuthorizationPolicy Policy { get; } = new AuthorizationPolicyBuilder(Scheme).RequireAuthenticatedUser().Build();

    /// <summary>
    /// Gives every controller endpoint exactly one gate: <see cref="ExternalApiAttribute"/> endpoints get
    /// <see cref="Policy"/> and the per-client rate limit; everything else gets the active-user gate (ADR-012), as before.
    /// Conventions run after the attributes are read, so the marker on the controller decides.
    /// </summary>
    public static TBuilder ApplyAccessGates<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
    {
        builder.Add(endpoint =>
        {
            if (endpoint.Metadata.OfType<ExternalApiAttribute>().Any())
            {
                endpoint.Metadata.Add(Policy);
                endpoint.Metadata.Add(new EnableRateLimitingAttribute(RateLimitPolicy));
            }
            else
            {
                endpoint.Metadata.Add(new AuthorizeAttribute(Policies.ActiveUser));
            }
        });
        return builder;
    }
}

/// <summary>Claims on an API-key caller. Not a person: there is no "sub", so nothing treats it as a ForgeSuite user.</summary>
public static class ExternalClaimNames
{
    public const string ClientId = "client_id";
    public const string KeyId = "key_id";
    public const string Scope = "scope";
}

/// <summary>Scope names (DB design M13). DevGate seeds them; endpoints in any module ask for them.</summary>
public static class ExternalScopes
{
    public const string StockRead = "stock.read";
    public const string StockReserve = "stock.reserve";
    public const string RequestsRead = "requests.read";
    public const string IncidentsCreate = "incidents.create";
    public const string UsageRead = "usage.read";
}

/// <summary>
/// Marks a controller as part of the external API: API key only, rate limited per client, and listed in the
/// <see cref="ExternalApi.DocumentName"/> OpenAPI document (that is the group name below) instead of the web app's.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class ExternalApiAttribute : Attribute, IApiDescriptionGroupNameProvider
{
    public string GroupName => ExternalApi.DocumentName;
}

/// <summary>
/// The caller's client must hold <paramref name="scope"/>. Deliberately not an <see cref="AuthorizeAttribute"/>: a bare
/// [Authorize] pulls in the default policy, which is the active-user gate, and an API-key caller is not a user.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequireScopeAttribute(string scope) : Attribute, IAuthorizationRequirementData
{
    public string Scope { get; } = scope;

    public IEnumerable<IAuthorizationRequirement> GetRequirements() => [new ScopeRequirement(Scope)];
}

public sealed record ScopeRequirement(string Scope) : IAuthorizationRequirement;

/// <summary>
/// Succeeds when the API-key identity carries the scope. Only that identity counts: Keycloak tokens have a "scope"
/// claim of their own ("openid profile email"), which must never satisfy this.
/// </summary>
public sealed class ScopeHandler : AuthorizationHandler<ScopeRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, ScopeRequirement requirement)
    {
        if (context.User.Identities.Any(i => i.AuthenticationType == ExternalApi.Scheme && i.HasClaim(ExternalClaimNames.Scope, requirement.Scope)))
            context.Succeed(requirement);
        return Task.CompletedTask;
    }
}
