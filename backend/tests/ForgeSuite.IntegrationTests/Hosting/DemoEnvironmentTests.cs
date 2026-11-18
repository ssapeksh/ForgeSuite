using System.Net;
using System.Net.Http.Headers;
using ForgeSuite.Api;
using ForgeSuite.Modules.Core.Infrastructure.Persistence;
using ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ForgeSuite.IntegrationTests.Hosting;

/// <summary>
/// The Demo environment (ADR-019): the container stack runs with production settings, except that the opt-in demo
/// seeders may run, and TLS ends in front of the API so it doesn't redirect to HTTPS itself.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class DemoEnvironmentTests(ForgeSuiteApiFactory factory)
{
    private const string AliceKeycloakId = "de000000-0000-4000-8000-000000000001";

    [Fact]
    public async Task TheDemoSeeders_RunInDemo_ButNotInProduction()
    {
        // A database of its own: the shared one must be seeded first by DemoOrganizationSeederTests (ISSUE-092).
        var own = new ForgeSuiteApiFactory();
        await own.InitializeAsync();
        try
        {
            await using (var production = own.WithWebHostBuilder(builder => AskForDemoData(builder, Environments.Production)))
            {
                var (organisation, catalog) = await DemoDataAsync(production); // starting the host runs Program, seeders included
                Assert.False(organisation);
                Assert.False(catalog);
            }

            await using (var demo = own.WithWebHostBuilder(builder => AskForDemoData(builder, HostEnvironments.Demo)))
            {
                var (organisation, catalog) = await DemoDataAsync(demo);
                Assert.True(organisation);
                Assert.True(catalog);
            }
        }
        finally
        {
            await ((IAsyncLifetime)own).DisposeAsync();
        }
    }

    [Fact]
    public async Task Demo_HasNoOpenApiDocument_LikeProduction()
    {
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().GetAsync("/openapi/v1.json")).StatusCode); // Testing has it

        await using var demo = factory.WithWebHostBuilder(builder => builder.UseEnvironment(HostEnvironments.Demo));
        var admin = demo.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Tokens.Create($"demo-admin-{Guid.NewGuid():N}", "Admin"));

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/users/me")).StatusCode); // signed in and Active
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/openapi/v1.json")).StatusCode);
    }

    [Fact]
    public void Demo_WontStart_WithoutAPepper()
    {
        using var demo = factory.WithWebHostBuilder(builder => builder.UseEnvironment(HostEnvironments.Demo).UseSetting("DevGate:KeyPepper", ""));

        var error = Assert.ThrowsAny<Exception>(() => demo.CreateClient()); // starting the host runs ValidateOnStart
        Assert.Contains("DevGate:KeyPepper", error.ToString());
    }

    [Theory]
    [InlineData(HostEnvironments.Testing, null, HttpStatusCode.TemporaryRedirect)] // on unless switched off
    [InlineData(HostEnvironments.Testing, "false", HttpStatusCode.OK)]
    [InlineData(HostEnvironments.Demo, null, HttpStatusCode.OK)] // appsettings.Demo.json: TLS ends at the gateway
    public async Task HttpsRedirection_FollowsTheSetting(string environment, string? redirect, HttpStatusCode expected)
    {
        await using var host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment).UseSetting("https_port", "443"); // a known HTTPS port, so redirecting is possible
            if (redirect is not null)
                builder.UseSetting("Https:Redirect", redirect);
        });
        var client = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/health/live");

        Assert.Equal(expected, response.StatusCode);
    }

    private static void AskForDemoData(IWebHostBuilder builder, string environment) =>
        builder.UseEnvironment(environment)
            .UseSetting("Seed:DemoOrganization", "true")
            .UseSetting("Seed:DemoCatalog", "true");

    private static async Task<(bool Organisation, bool Catalog)> DemoDataAsync(WebApplicationFactory<Program> host)
    {
        using var scope = host.Services.CreateScope();
        var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var stock = scope.ServiceProvider.GetRequiredService<StockPilotDbContext>();
        return (await core.AppUsers.AnyAsync(u => u.ExternalSubjectId == AliceKeycloakId),
                await stock.Products.AnyAsync(p => p.Sku == "LAP-001"));
    }
}
