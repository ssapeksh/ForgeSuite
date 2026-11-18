using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ForgeSuite.Gateway.Tests;

/// <summary>What a destination received, as it echoes it back.</summary>
public sealed record Echo(string Destination, string Path, string Host, string ForwardedFor, string ForwardedProto, string ForwardedHost);

/// <summary>
/// Stand-ins for the API, the web app and Keycloak, on real sockets (YARP forwards over HTTP, not in memory). Each
/// answers with what it received; "keycloak" also sends its own framing rules, like the real one.
/// </summary>
public sealed class EchoDestinations : IAsyncLifetime
{
    private readonly List<WebApplication> _apps = [];

    public string Api { get; private set; } = "";
    public string Web { get; private set; } = "";
    public string Keycloak { get; private set; } = "";

    public async Task InitializeAsync()
    {
        Api = await StartAsync("api");
        Web = await StartAsync("web");
        Keycloak = await StartAsync("keycloak", ownPolicy: true);
    }

    public async Task DisposeAsync()
    {
        foreach (var app in _apps)
            await app.DisposeAsync();
    }

    private async Task<string> StartAsync(string name, bool ownPolicy = false)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        app.Run(context =>
        {
            var response = context.Response.Headers;
            response["X-Destination"] = name;
            response.Server = "echo/1.0";
            if (ownPolicy)
            {
                response.XFrameOptions = "SAMEORIGIN";
                response.ContentSecurityPolicy = "frame-ancestors 'self'";
            }

            var request = context.Request.Headers;
            return context.Response.WriteAsJsonAsync(new Echo(
                name, $"{context.Request.Path}{context.Request.QueryString}", request.Host.ToString(),
                request["X-Forwarded-For"].ToString(), request["X-Forwarded-Proto"].ToString(), request["X-Forwarded-Host"].ToString()));
        });

        await app.StartAsync();
        _apps.Add(app);
        return app.Urls.Single();
    }
}
