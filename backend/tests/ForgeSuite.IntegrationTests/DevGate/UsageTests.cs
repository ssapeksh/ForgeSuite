using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.DevGate.Api.Contracts;
using ForgeSuite.Modules.DevGate.Application;
using ForgeSuite.Modules.DevGate.Domain;
using ForgeSuite.Modules.DevGate.Infrastructure.Persistence;
using ForgeSuite.Modules.DevGate.Infrastructure.Usage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.IntegrationTests.DevGate;

/// <summary>
/// Phase 4 · P4-3: usage of the external API. Recorded per call with an accepted key (403 and 429 too, never 401),
/// buffered and written in batches, reported to admins and to the client itself, purged after 90 days.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class UsageTests(ForgeSuiteApiFactory factory) : IAsyncLifetime
{
    private const string WhoAmI = "/external/v1/whoami";
    private const string Balances = "/external/v1/stock/balances";
    private const string MyUsage = "/external/v1/usage";
    private const int ThreePerHourPlan = 901; // the same test-only plan as ExternalApiTests
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _admin = factory.CreateClientAs("usage-admin", Roles.Admin);
    private Guid _adminId;

    public async Task InitializeAsync()
    {
        _adminId = (await _admin.GetFromJsonAsync<JsonElement>("/api/users/me", Json)).GetProperty("id").GetGuid();
        await WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
            $"""
             IF NOT EXISTS (SELECT 1 FROM devgate.RateLimitPolicies WHERE Id = {ThreePerHourPlan})
                 INSERT devgate.RateLimitPolicies (Id, Code, Algorithm, PermitLimit, WindowSeconds, IsActive)
                 VALUES ({ThreePerHourPlan}, 'TEST-3-PER-HOUR', 'FixedWindow', 3, 3600, 1);
             IF NOT EXISTS (SELECT 1 FROM devgate.SubscriptionPlans WHERE Id = {ThreePerHourPlan})
                 INSERT devgate.SubscriptionPlans (Id, Code, Name, RateLimitPolicyId, MonthlyQuota, IsActive)
                 VALUES ({ThreePerHourPlan}, 'TEST', 'Test: 3 per hour', {ThreePerHourPlan}, NULL, 1);
             """));
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task EachServedCall_IsOneRow_WithTheRouteTemplate_NeverTheUrl()
    {
        var (client, key) = await ClientWithKeyAsync(ExternalScopes.StockRead);
        var caller = KeyClient(key.ApiKey);

        Assert.Equal(HttpStatusCode.OK, (await caller.GetAsync($"{Balances}?sku=PRIVATE-PARTNER-NOTE&page=1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await caller.GetAsync(WhoAmI)).StatusCode);
        await FlushAsync();

        var rows = await RowsAsync(client.Id);
        Assert.Equal([("GET", "external/v1/stock/balances", 200, 1), ("GET", "external/v1/whoami", 200, 1)],
            rows.Select(r => (r.HttpMethod, r.RouteTemplate, r.StatusCode, r.Units)).Order());
        Assert.All(rows, r => Assert.NotNull(r.ApiCredentialId));
        Assert.DoesNotContain(rows, r => r.RouteTemplate.Contains("PRIVATE", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ScopeAndRateLimitRefusals_AreRecorded_ButCallsWithoutAnAcceptedKeyAreNot()
    {
        var (client, key) = await ClientWithKeyAsync(); // no scopes
        await ChangePlanAsync(client.Id, ThreePerHourPlan);
        var caller = KeyClient(key.ApiKey);

        // Authorization refuses before the rate limiter runs, so the 403 doesn't use a permit (ISSUE-069).
        Assert.Equal(HttpStatusCode.Forbidden, (await caller.GetAsync(Balances)).StatusCode);
        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.OK, (await caller.GetAsync(WhoAmI)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await caller.GetAsync(WhoAmI)).StatusCode);
        ApiKeyFormat.TryParse(key.ApiKey, out var keyId, out _);
        Assert.Equal(HttpStatusCode.Unauthorized, (await KeyClient($"fsk_{keyId}_{new string('z', 43)}").GetAsync(WhoAmI)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await KeyClient(null).GetAsync($"{WhoAmI}?k={key.ApiKey}")).StatusCode);
        await FlushAsync();

        var rows = await RowsAsync(client.Id);
        Assert.Equal([(200, 1), (200, 1), (200, 1), (403, 1), (429, 0)], rows.Select(r => (r.StatusCode, r.Units)).Order());
    }

    [Fact]
    public async Task TheAdminReport_HasEveryDay_TheBusiestRoutes_AndTheMonthAgainstTheQuota()
    {
        var (client, key) = await ClientWithKeyAsync(ExternalScopes.StockRead);
        var caller = KeyClient(key.ApiKey);
        for (var i = 0; i < 3; i++)
            await caller.GetAsync(WhoAmI);
        await caller.GetAsync(Balances);
        await FlushAsync();

        var report = await _admin.GetFromJsonAsync<ClientUsageDto>($"/api/clients/{client.Id}/usage", Json);

        Assert.Equal(31, report!.Days.Count); // the last 30 days and today, zeros included
        var today = report.Days[^1];
        Assert.Equal((DateOnly.FromDateTime(DateTime.UtcNow), 4, 4, 4, 0, 0, 0), (today.Date, today.Requests, today.Units, today.Succeeded,
            today.ClientErrors, today.RateLimited, today.ServerErrors));
        Assert.Equal([("external/v1/whoami", 3), ("external/v1/stock/balances", 1)], report.TopRoutes.Select(r => (r.RouteTemplate, r.Requests)));
        Assert.Equal(("FREE", 4L, (long?)10_000, (decimal?)0.0m), (report.Plan, report.MonthToDate.Units, report.MonthToDate.MonthlyQuota,
            report.MonthToDate.PercentUsed));

        Assert.Equal(HttpStatusCode.Forbidden, (await factory.CreateClientAs("usage-requester", Roles.Requester).GetAsync($"/api/clients/{client.Id}/usage")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _admin.GetAsync($"/api/clients/{Guid.NewGuid()}/usage")).StatusCode);
        var tooLong = await _admin.GetAsync($"/api/clients/{client.Id}/usage?fromUtc=2026-01-01T00:00:00Z&toUtc=2026-06-01T00:00:00Z");
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Contains("usage.range_invalid", await tooLong.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TheSummary_HasEveryClient_ThisMonthOnly_HighestShareFirst_AndUnlimitedLast() // P6-3, ISSUE-080
    {
        // Other tests' clients share this database, so the totals are checked as a difference, and the order on these four.
        var (busy, _) = await ClientWithKeyAsync(); // FREE: 10 000 units a month
        var (quiet, _) = await ClientWithKeyAsync();
        var (idle, _) = await ClientWithKeyAsync();
        var (unlimited, _) = await ClientWithKeyAsync();
        await ChangePlanAsync(unlimited.Id, ThreePerHourPlan); // no quota
        var before = (await _admin.GetFromJsonAsync<UsageSummaryDto>("/api/usage", Json))!.Totals;

        var now = DateTimeOffset.UtcNow;
        var monthStart = UsagePeriod.MonthStart(now);
        await WithDbAsync(async db =>
        {
            db.ApiUsageRecords.AddRange(Calls(busy.Id, 37, 200, now));
            db.ApiUsageRecords.AddRange(Calls(busy.Id, 1, 404, now).Concat(Calls(busy.Id, 1, 429, now)).Concat(Calls(busy.Id, 1, 500, now)));
            db.ApiUsageRecords.AddRange(Calls(busy.Id, 1, 200, monthStart)); // the first instant of the month counts
            db.ApiUsageRecords.AddRange(Calls(busy.Id, 5, 200, monthStart.AddTicks(-1))); // last month doesn't
            db.ApiUsageRecords.AddRange(Calls(quiet.Id, 10, 200, now));
            db.ApiUsageRecords.AddRange(Calls(unlimited.Id, 500, 200, now));
            return await db.SaveChangesAsync();
        });

        var summary = (await _admin.GetFromJsonAsync<UsageSummaryDto>("/api/usage", Json))!;

        Assert.Equal(DateOnly.FromDateTime(monthStart.UtcDateTime), summary.MonthStart);
        var row = summary.Clients.ToDictionary(c => c.ClientId);
        Assert.Equal((41L, 40L, (long?)10_000, (decimal?)0.4m, "FREE"),
            (row[busy.Id].Requests, row[busy.Id].Units, row[busy.Id].MonthlyQuota, row[busy.Id].PercentUsed, row[busy.Id].Plan));
        Assert.Equal((10L, 10L, (decimal?)0.1m), (row[quiet.Id].Requests, row[quiet.Id].Units, row[quiet.Id].PercentUsed));
        Assert.Equal((0L, 0L, (decimal?)0.0m, true), (row[idle.Id].Requests, row[idle.Id].Units, row[idle.Id].PercentUsed, row[idle.Id].IsActive));
        Assert.Equal((500L, (long?)null, (decimal?)null), (row[unlimited.Id].Units, row[unlimited.Id].MonthlyQuota, row[unlimited.Id].PercentUsed));

        var order = summary.Clients.Select(c => c.ClientId).ToList();
        Assert.True(order.IndexOf(busy.Id) < order.IndexOf(quiet.Id) && order.IndexOf(quiet.Id) < order.IndexOf(idle.Id)
                    && order.IndexOf(idle.Id) < order.IndexOf(unlimited.Id), "highest share first, unlimited plans last");
        Assert.DoesNotContain(summary.Clients.SkipWhile(c => c.PercentUsed is not null), c => c.PercentUsed is not null); // no quota after unlimited

        var after = summary.Totals;
        Assert.Equal((551L, 550L, 548L, 1L, 1L, 1L), (after.Requests - before.Requests, after.Units - before.Units, after.Succeeded - before.Succeeded,
            after.ClientErrors - before.ClientErrors, after.RateLimited - before.RateLimited, after.ServerErrors - before.ServerErrors));
        Assert.Equal(after.Requests, summary.Clients.Sum(c => c.Requests));
        Assert.Equal(after.Units, summary.Clients.Sum(c => c.Units));

        Assert.Equal(HttpStatusCode.Forbidden, (await factory.CreateClientAs("usage-requester", Roles.Requester).GetAsync("/api/usage")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/api/usage")).StatusCode);
    }

    [Fact]
    public async Task AClient_SeesOnlyItsOwnUsage_AndOnlyWithUsageRead()
    {
        var (_, other) = await ClientWithKeyAsync();
        await KeyClient(other.ApiKey).GetAsync(WhoAmI); // someone else's call
        var (client, key) = await ClientWithKeyAsync();
        var caller = KeyClient(key.ApiKey);
        await caller.GetAsync(WhoAmI);

        Assert.Equal(HttpStatusCode.Forbidden, (await caller.GetAsync(MyUsage)).StatusCode); // no usage.read yet: also recorded
        await SetScopesAsync(client.Id, ExternalScopes.UsageRead);
        await FlushAsync();

        var mine = await caller.GetFromJsonAsync<ExternalUsageDto>(MyUsage, Json);

        Assert.Equal(("FREE", 2L, 31), (mine!.Plan, mine.MonthToDate.Units, mine.Days.Count)); // whoami + the 403, not the other client's
        Assert.Equal(2, mine.Days[^1].Requests);
    }

    [Fact]
    public async Task ThePurge_DeletesOnlyRecordsPastTheRetentionPeriod()
    {
        var (client, _) = await ClientWithKeyAsync();
        var now = DateTimeOffset.UtcNow;
        await WithDbAsync(async db =>
        {
            db.ApiUsageRecords.AddRange(
                new ApiUsageRecord(client.Id, null, "GET", "external/v1/whoami", 200, 5, now.AddDays(-91)),
                new ApiUsageRecord(client.Id, null, "GET", "external/v1/whoami", 200, 5, now.AddDays(-89)),
                new ApiUsageRecord(client.Id, null, "GET", "external/v1/whoami", 200, 5, now));
            return await db.SaveChangesAsync();
        });

        using (var scope = factory.Services.CreateScope())
            Assert.True(await scope.ServiceProvider.GetRequiredService<PurgeUsageRecords>().RunOnceAsync(batchSize: 2, CancellationToken.None) >= 1);

        Assert.Equal([now.AddDays(-89), now], (await RowsAsync(client.Id)).Select(r => r.OccurredAtUtc).Order(),
            new ToTheSecond());
    }

    [Fact]
    public async Task TheBackgroundWriter_SavesBatches_AndFlushesWhatsLeftAtShutdown()
    {
        var (client, key) = await ClientWithKeyAsync();

        // Writer on, every 100 ms: the row appears without anyone flushing.
        await using (var host = factory.WithWebHostBuilder(b => b.UseSetting($"{UsageWriterOptions.Section}:Enabled", "true")
                         .UseSetting($"{UsageWriterOptions.Section}:FlushInterval", "00:00:00.100")))
        {
            var caller = host.CreateClient();
            caller.DefaultRequestHeaders.Add(ExternalApi.HeaderName, key.ApiKey);
            await caller.GetAsync(WhoAmI);
            await WaitForRowsAsync(client.Id, 1);

            // Writer on, but a 10-minute window: only shutdown can write the second call.
            await using var slow = factory.WithWebHostBuilder(b => b.UseSetting($"{UsageWriterOptions.Section}:Enabled", "true")
                .UseSetting($"{UsageWriterOptions.Section}:FlushInterval", "00:10:00"));
            var slowCaller = slow.CreateClient();
            slowCaller.DefaultRequestHeaders.Add(ExternalApi.HeaderName, key.ApiKey);
            await slowCaller.GetAsync(WhoAmI);
            await Task.Delay(200);
            Assert.Single(await RowsAsync(client.Id));
        }

        Assert.Equal(2, (await RowsAsync(client.Id)).Count); // written when the host stopped
    }

    // ---------- helpers ----------

    private async Task FlushAsync() => await factory.Services.GetRequiredService<IUsageRecorder>().FlushAsync(CancellationToken.None);

    private static IEnumerable<ApiUsageRecord> Calls(Guid clientId, int count, int status, DateTimeOffset at) =>
        Enumerable.Range(0, count).Select(_ => new ApiUsageRecord(clientId, null, "GET", "external/v1/whoami", status, 5, at));

    private HttpClient KeyClient(string? key)
    {
        var client = factory.CreateClient();
        if (key is not null)
            client.DefaultRequestHeaders.TryAddWithoutValidation(ExternalApi.HeaderName, key);
        return client;
    }

    private async Task<(ClientDto Client, IssuedKeyDto Key)> ClientWithKeyAsync(params string[] scopes)
    {
        var created = await _admin.PostAsJsonAsync("/api/clients",
            new { name = $"Use {Guid.NewGuid():N}"[..20], ownerUserId = _adminId, contactEmail = "dev@partner.example" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var client = (await created.Content.ReadFromJsonAsync<ClientDto>(Json))!;
        if (scopes.Length > 0)
            client = await SetScopesAsync(client.Id, scopes);

        var issued = await _admin.PostAsJsonAsync($"/api/clients/{client.Id}/keys", new { expiresAtUtc = (DateTimeOffset?)null });
        Assert.Equal(HttpStatusCode.Created, issued.StatusCode);
        return (client, (await issued.Content.ReadFromJsonAsync<IssuedKeyDto>(Json))!);
    }

    private Task<ClientDto> SetScopesAsync(Guid clientId, params string[] scopes) => PutAsync(clientId, "scopes", new { scopes });

    private Task<ClientDto> ChangePlanAsync(Guid clientId, int planId) => PutAsync(clientId, "plan", new { planId });

    private async Task<ClientDto> PutAsync(Guid clientId, string what, object body)
    {
        var current = await _admin.GetFromJsonAsync<ClientDto>($"/api/clients/{clientId}", Json);
        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/clients/{clientId}/{what}") { Content = JsonContent.Create(body) };
        request.Headers.TryAddWithoutValidation("If-Match", current!.ETag);
        var response = await _admin.SendAsync(request);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{what}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<ClientDto>(Json))!;
    }

    private async Task<List<ApiUsageRecord>> RowsAsync(Guid clientId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<DevGateDbContext>().ApiUsageRecords.AsNoTracking()
            .Where(r => r.ApiClientId == clientId).ToListAsync();
    }

    private async Task WaitForRowsAsync(Guid clientId, int count)
    {
        for (var waited = TimeSpan.Zero; waited < TimeSpan.FromSeconds(10); waited += TimeSpan.FromMilliseconds(50))
        {
            if ((await RowsAsync(clientId)).Count >= count)
                return;
            await Task.Delay(50);
        }

        Assert.Fail($"The background writer didn't save {count} usage row(s) within 10 s.");
    }

    private async Task WithDbAsync(Func<DevGateDbContext, Task<int>> action)
    {
        using var scope = factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<DevGateDbContext>());
    }

    /// <summary>SQL Server's datetimeoffset keeps 100 ns; .NET's clock may differ in the last digits after a round trip.</summary>
    private sealed class ToTheSecond : IEqualityComparer<DateTimeOffset>
    {
        public bool Equals(DateTimeOffset x, DateTimeOffset y) => Math.Abs((x - y).TotalSeconds) < 1;

        public int GetHashCode(DateTimeOffset obj) => 0;
    }
}
