using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.IntegrationTests.Hosting;

/// <summary>
/// Behind the gateway (ADR-020) the API believes X-Forwarded-Proto/Host only from the configured networks, so the links
/// it builds point at the public origin; from anywhere else the headers are ignored.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ForwardedHeadersTests(ForgeSuiteApiFactory factory)
{
    private const string StackNetwork = "172.31.250.0/24";

    [Theory]
    [InlineData(StackNetwork, "172.31.250.10", "https://localhost:8443/api/requests/")] // the gateway
    [InlineData(StackNetwork, "10.1.2.3", "http://localhost/api/requests/")]           // anyone else: ignored
    [InlineData(null, "172.31.250.10", "http://localhost/api/requests/")]              // not configured: ignored
    public async Task TheLocationOfANewRequest_NamesThePublicOrigin_OnlyWhenTheGatewaySentIt(
        string? knownNetwork, string remoteIp, string expectedPrefix)
    {
        await using var host = factory.WithWebHostBuilder(builder =>
        {
            if (knownNetwork is not null)
                builder.UseSetting("ForwardedHeaders:KnownNetworks:0", knownNetwork);
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new RemoteAddress(IPAddress.Parse(remoteIp))));
        });
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Tokens.Create($"fwd-{Guid.NewGuid():N}", "Admin"));
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        client.DefaultRequestHeaders.Add("X-Forwarded-Host", "localhost:8443");

        var response = await client.PostAsJsonAsync("/api/requests", new { title = "Forwarded headers", description = "Where does Location point?" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.StartsWith(expectedPrefix, response.Headers.Location!.ToString(), StringComparison.Ordinal);
    }

    /// <summary>The in-memory test server has no caller address; this plays the one a real socket would give.</summary>
    private sealed class RemoteAddress(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((HttpContext context, RequestDelegate nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = address;
                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
