using ForgeSuite.BuildingBlocks.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.IntegrationTests;

/// <summary>
/// ADR-012 + ADR-018: every controller endpoint has exactly one gate, decided by convention, so a new endpoint can't be
/// left open by forgetting an attribute: the active-user gate, or (for [ExternalApi]) the API-key policy and the
/// per-client rate limit, never both.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AccessGateTests(ForgeSuiteApiFactory factory)
{
    [Fact]
    public void EveryControllerEndpoint_HasExactlyOneGate()
    {
        factory.CreateClient(); // starts the host, so its endpoints exist
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<ControllerActionDescriptor>() is not null)
            .ToList();

        var external = endpoints.Where(e => e.Metadata.GetMetadata<ExternalApiAttribute>() is not null).ToList();
        var internalOnes = endpoints.Except(external).ToList();

        Assert.Equal(["/external/v1/stock/balances", "/external/v1/usage", "/external/v1/whoami"],
            external.Select(e => "/" + e.RoutePattern.RawText).Order());
        Assert.All(external, e =>
        {
            Assert.Contains(e.Metadata.GetOrderedMetadata<AuthorizationPolicy>(), p => p.AuthenticationSchemes.SequenceEqual([ExternalApi.Scheme]));
            Assert.DoesNotContain(e.Metadata.GetOrderedMetadata<IAuthorizeData>(), a => a.Policy == Policies.ActiveUser);
            Assert.Equal(ExternalApi.RateLimitPolicy, e.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName);
        });

        Assert.NotEmpty(internalOnes);
        Assert.All(internalOnes, e =>
        {
            Assert.Contains(e.Metadata.GetOrderedMetadata<IAuthorizeData>(), a => a.Policy == Policies.ActiveUser);
            Assert.DoesNotContain(e.Metadata.GetOrderedMetadata<AuthorizationPolicy>(), p => p.AuthenticationSchemes.Contains(ExternalApi.Scheme));
            Assert.Null(e.Metadata.GetMetadata<EnableRateLimitingAttribute>());
            Assert.False(e.RoutePattern.RawText!.StartsWith("external", StringComparison.OrdinalIgnoreCase), e.RoutePattern.RawText);
        });
    }
}
