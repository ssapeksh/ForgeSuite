using System.Net.Http.Headers;
using ForgeSuite.Modules.Core.Domain;
using ForgeSuite.Modules.Core.Infrastructure.Persistence;
using ForgeSuite.Modules.DevGate;
using ForgeSuite.Modules.DevGate.Application;
using ForgeSuite.Modules.DevGate.Infrastructure.Persistence;
using ForgeSuite.Modules.FlowForge.Infrastructure.Persistence;
using ForgeSuite.Modules.IncidentHub;
using ForgeSuite.Modules.IncidentHub.Infrastructure.Persistence;
using ForgeSuite.Modules.StockPilot;
using ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;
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

    /// <summary>DevGate's key pepper in the test host (ADR-006); tests use it to check stored hashes.</summary>
    public const string TestPepper = "integration-tests-only-pepper-0123456789abcdef";

    /// <summary>
    /// A client for an approved user: carries a valid token for <paramref name="subject"/>, and their account exists
    /// and is Active (pre-provisioned if it didn't exist yet), so the active-user gate (ADR-012) lets them in.
    /// </summary>
    public HttpClient CreateClientAs(string subject, params string[] roles)
    {
        EnsureActiveUser(subject);
        return CreatePendingClientAs(subject, roles);
    }

    /// <summary>
    /// A client for someone who just registered: only the token, no account yet. Their first call creates the account
    /// the way production does (just-in-time), so it starts Pending unless the token carries Admin.
    /// </summary>
    public HttpClient CreatePendingClientAs(string subject, params string[] roles) => CreateClientWithToken(Tokens.Create(subject, roles));

    /// <summary>A client that sends exactly <paramref name="token"/>, e.g. one from <see cref="TestTokens.CreateWithEmail"/>.</summary>
    public HttpClient CreateClientWithToken(string token)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private void EnsureActiveUser(string subject)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        if (db.AppUsers.Any(x => x.ExternalSubjectId == subject))
            return;

        db.AppUsers.Add(AppUser.PreProvision(subject, subject, email: null, TimeProvider.System));
        db.SaveChanges();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:ForgeSuite", _connectionString);
        // Background jobs (ADR-016) would race the tests; BackgroundJobTests runs them explicitly.
        builder.UseSetting($"{StockPilotModule.ReservationExpirySection}:Enabled", "false");
        builder.UseSetting($"{StockPilotModule.IdempotencyPurgeSection}:Enabled", "false");
        builder.UseSetting($"{IncidentHubModule.SlaEscalationSection}:Enabled", "false"); // EscalationTests runs it explicitly
        builder.UseSetting($"{DevGateOptions.Section}:KeyPepper", TestPepper); // Testing isn't Development: no fallback pepper
        // API usage (P4-3) stays buffered: tests flush it with IUsageRecorder.FlushAsync; UsageTests runs the writer and the purge itself.
        builder.UseSetting($"{UsageWriterOptions.Section}:Enabled", "false");
        builder.UseSetting($"{DevGateModule.UsagePurgeSection}:Enabled", "false");
        foreach (var (key, value) in Tokens.ApiSettings)
            builder.UseSetting(key, value);
    }

    public async Task InitializeAsync()
    {
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<CoreDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<FlowForgeDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<StockPilotDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<IncidentHubDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<DevGateDbContext>().Database.MigrateAsync();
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
