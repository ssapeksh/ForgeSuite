using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ForgeSuite.Gateway.Tests;

/// <summary>
/// The gateway (ADR-020): one origin in front of the web app, the API and Keycloak; security headers on what browsers
/// get; HTTPS only (HSTS for real host names); a per-IP limit on the external API.
/// </summary>
public sealed class GatewayTests(EchoDestinations echo) : IClassFixture<EchoDestinations>
{
    private const string Csp = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self' data:; connect-src 'self'; frame-src 'none'; frame-ancestors 'none'; object-src 'none'; base-uri 'self'; form-action 'self'";

    private WebApplicationFactory<Program> Gateway(params (string Key, string Value)[] settings) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ReverseProxy:Clusters:api:Destinations:api:Address", echo.Api);
            builder.UseSetting("ReverseProxy:Clusters:web:Destinations:web:Address", echo.Web);
            builder.UseSetting("ReverseProxy:Clusters:keycloak:Destinations:keycloak:Address", echo.Keycloak);
            builder.UseSetting("ReverseProxy:Clusters:api:HealthCheck:Active:Enabled", "false"); // no probes in tests
            builder.UseSetting("https_port", "8443");
            foreach (var (key, value) in settings)
                builder.UseSetting(key, value);
        });

    private static HttpClient Client(WebApplicationFactory<Program> gateway, string baseAddress = "https://localhost") =>
        gateway.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri(baseAddress), AllowAutoRedirect = false });

    [Theory]
    [InlineData("/api/requests?page=2", "api")]
    [InlineData("/external/v1/whoami", "api")]
    [InlineData("/health/ready", "api")]
    [InlineData("/auth/realms/forgesuite/.well-known/openid-configuration", "keycloak")]
    [InlineData("/", "web")]
    [InlineData("/requests/42", "web")] // a client-side route: nginx answers it with index.html
    public async Task EachPath_GoesToItsDestination_Unchanged(string path, string destination)
    {
        await using var gateway = Gateway();

        var echoed = await Client(gateway).GetFromJsonAsync<Echo>(path);

        Assert.Equal(destination, echoed!.Destination);
        Assert.Equal(path, echoed.Path);
    }

    [Fact]
    public async Task Destinations_LearnTheOriginalHostAndScheme_AndAClientCantForgeThem()
    {
        await using var gateway = Gateway();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/requests");
        request.Headers.Add("X-Forwarded-Host", "evil.example");
        request.Headers.Add("X-Forwarded-Proto", "http");
        request.Headers.Add("X-Forwarded-For", "6.6.6.6");

        var response = await Client(gateway, "https://forgesuite.example").SendAsync(request);
        var echoed = await response.Content.ReadFromJsonAsync<Echo>();

        Assert.Equal("forgesuite.example", echoed!.ForwardedHost); // what the browser asked for, so links point back here
        Assert.Equal("https", echoed.ForwardedProto);
        Assert.DoesNotContain("6.6.6.6", echoed.ForwardedFor);      // replaced, not appended to
        Assert.NotEqual("forgesuite.example", echoed.Host);         // the destination's own address
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/api/requests")]
    public async Task WebAndApiResponses_CarryTheSecurityHeaders(string path)
    {
        await using var gateway = Gateway();

        var response = await Client(gateway).GetAsync(path);

        var headers = response.Headers;
        Assert.Equal(Csp, Assert.Single(headers.GetValues("Content-Security-Policy")));
        Assert.Equal("DENY", Assert.Single(headers.GetValues("X-Frame-Options")));
        Assert.Equal("nosniff", Assert.Single(headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("strict-origin-when-cross-origin", Assert.Single(headers.GetValues("Referrer-Policy")));
        Assert.Equal("same-origin", Assert.Single(headers.GetValues("Cross-Origin-Opener-Policy")));
        Assert.True(headers.Contains("Permissions-Policy"));
        Assert.False(headers.Contains("Server")); // "echo/1.0" from the destination doesn't get out
    }

    [Fact]
    public async Task KeycloakResponses_KeepTheirOwnPolicy_ButStillGetNoSniff()
    {
        await using var gateway = Gateway();

        var response = await Client(gateway).GetAsync("/auth/realms/forgesuite/account");

        var headers = response.Headers;
        Assert.Equal("SAMEORIGIN", Assert.Single(headers.GetValues("X-Frame-Options")));
        Assert.Equal("frame-ancestors 'self'", Assert.Single(headers.GetValues("Content-Security-Policy")));
        Assert.Equal("nosniff", Assert.Single(headers.GetValues("X-Content-Type-Options")));
        Assert.False(headers.Contains("Permissions-Policy"));
    }

    [Theory]
    [InlineData("https://forgesuite.example", true)]
    [InlineData("https://localhost", false)] // HSTS is per host, not per port: it would force HTTPS on every local server
    public async Task Hsts_IsSentForRealHostNames_NotForLocalhost(string origin, bool expected)
    {
        await using var gateway = Gateway();

        var response = await Client(gateway, origin).GetAsync("/");

        Assert.Equal(expected, response.Headers.Contains("Strict-Transport-Security"));
        if (expected)
            Assert.Equal("max-age=31536000", Assert.Single(response.Headers.GetValues("Strict-Transport-Security")));
    }

    [Fact]
    public async Task PlainHttp_IsRedirectedToHttps_WithoutReachingADestination()
    {
        await using var gateway = Gateway();

        var response = await Client(gateway, "http://localhost").GetAsync("/requests/42?tab=history");

        Assert.Equal(HttpStatusCode.TemporaryRedirect, response.StatusCode);
        Assert.Equal("https://localhost:8443/requests/42?tab=history", response.Headers.Location!.ToString());
        Assert.False(response.Headers.Contains("X-Destination"));
        Assert.False(response.Headers.Contains("Strict-Transport-Security")); // HSTS only ever travels over HTTPS
    }

    [Fact]
    public async Task TheExternalApi_IsLimitedPerIp_AndTheRestIsNot()
    {
        await using var gateway = Gateway(("RateLimits:ExternalPerIp:PermitLimit", "2"), ("RateLimits:ExternalPerIp:Window", "00:01:00"));
        var client = Client(gateway);

        var external = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
            external.Add((await client.GetAsync("/external/v1/whoami")).StatusCode);
        var limited = await client.GetAsync("/external/v1/whoami");
        var app = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
            app.Add((await client.GetAsync("/api/requests")).StatusCode);

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], external);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(int.Parse(Assert.Single(limited.Headers.GetValues("Retry-After"))) is > 0 and <= 60);
        Assert.False(limited.Headers.Contains("X-Destination")); // refused at the gateway
        Assert.All(app, status => Assert.Equal(HttpStatusCode.OK, status));
    }

    [Fact]
    public async Task TheGatewaysOwnHealth_AnswersWithoutAnyDestination()
    {
        await using var gateway = Gateway(("ReverseProxy:Clusters:api:Destinations:api:Address", "http://127.0.0.1:9")); // nothing listens

        var response = await Client(gateway).GetAsync("/gateway/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }
}
