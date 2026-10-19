using System.Net.Http.Headers;
using ForgeSuite.Modules.Core.Infrastructure.Persistence;
using ForgeSuite.Modules.FlowForge.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.IntegrationTests;

/// <summary>
/// Hosts the real API against a throwaway SQL Server database (see ADR-007).
/// The server comes from FORGESUITE_TEST_SQLSERVER, or LocalDB when it is not set.
/// </summary>
public sealed class ForgeSuiteApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const string LocalDbServer =
        @"Server=(localdb)\MSSQLLocalDB;Trusted_Connection=True;TrustServerCertificate=True";

    private readonly string _connectionString = new SqlConnectionStringBuilder(
        Environment.GetEnvironmentVariable("FORGESUITE_TEST_SQLSERVER") ?? LocalDbServer)
    {
        InitialCatalog = $"ForgeSuite_Tests_{Guid.NewGuid():N}"
    }.ConnectionString;

    public TestTokens Tokens { get; } = new();

    /// <summary>A client whose requests carry a valid token for <paramref name="subject"/>.</summary>
    public HttpClient CreateClientAs(string subject, params string[] roles)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", Tokens.Create(subject, roles));
        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:ForgeSuite", _connectionString);
        foreach (var (key, value) in Tokens.ApiSettings)
            builder.UseSetting(key, value);
    }

    public async Task InitializeAsync()
    {
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<CoreDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<FlowForgeDbContext>().Database.MigrateAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        using (var scope = Services.CreateScope())
        {
            // One database holds every module's schema, so deleting it once removes them all.
            await scope.ServiceProvider.GetRequiredService<FlowForgeDbContext>().Database.EnsureDeletedAsync();
        }

        await DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ForgeSuiteApiFactory>
{
    public const string Name = "ForgeSuite API";
}
