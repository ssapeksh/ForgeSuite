using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.DevGate.Api.Contracts;
using ForgeSuite.Modules.DevGate.Domain;
using ForgeSuite.Modules.DevGate.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ForgeSuite.IntegrationTests.DevGate;

/// <summary>Phase 4 · P4-1 (ADR-006): API clients, scopes, plans, the key lifecycle and the admin audit trail.</summary>
[Collection(ApiCollection.Name)]
public sealed partial class ClientsAndKeysTests(ForgeSuiteApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _admin = factory.CreateClientAs("devgate-admin", Roles.Admin);
    private Guid _adminId;

    [GeneratedRegex("^fsk_[0-9A-Za-z]{12}_[0-9A-Za-z_-]{43}$")]
    private static partial Regex KeyShape();

    public async Task InitializeAsync() =>
        _adminId = (await _admin.GetFromJsonAsync<JsonElement>("/api/users/me", Json)).GetProperty("id").GetGuid();

    public Task DisposeAsync() => Task.CompletedTask;

    private static string UniqueName() => $"Partner {Guid.NewGuid():N}"[..20];

    private object NewClient(string? name = null, Guid? owner = null, int? planId = null) =>
        new { name = name ?? UniqueName(), description = "Online shop", ownerUserId = owner ?? _adminId, contactEmail = "dev@partner.example", planId };

    [Fact]
    public async Task Register_StartsOnTheFreePlan_WithNoScopes_AndOnlyAdminsMayAsk()
    {
        var response = await _admin.PostAsJsonAsync("/api/clients", NewClient());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var client = (await response.Content.ReadFromJsonAsync<ClientDto>(Json))!;
        Assert.Equal(("FREE", true, 0, "devgate-admin"), (client.PlanCode, client.IsActive, client.Scopes.Count, client.OwnerName));
        Assert.Equal(client.ETag, response.Headers.ETag?.Tag);

        var requester = factory.CreateClientAs("devgate-requester", Roles.Requester);
        Assert.Equal(HttpStatusCode.Forbidden, (await requester.GetAsync("/api/clients")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await requester.PostAsJsonAsync("/api/clients", NewClient())).StatusCode);
    }

    [Fact]
    public async Task BadRegistrations_AreRefused()
    {
        var name = UniqueName();
        await CreateAsync(name);

        await AssertProblemAsync(await _admin.PostAsJsonAsync("/api/clients", NewClient(name.ToUpperInvariant())), HttpStatusCode.Conflict, "client.name_taken");
        await AssertProblemAsync(await _admin.PostAsJsonAsync("/api/clients", NewClient(owner: Guid.NewGuid())), HttpStatusCode.BadRequest, "client.owner_unknown");
        await AssertProblemAsync(await _admin.PostAsJsonAsync("/api/clients", NewClient(planId: 99)), HttpStatusCode.BadRequest, "plan.unknown");
    }

    [Fact]
    public async Task Edits_NeedIfMatch_ScopesAndPlansChange_AndEveryChangeIsAudited()
    {
        var client = await CreateAsync();

        Assert.Equal((HttpStatusCode)428, (await SendAsync(HttpMethod.Put, $"/api/clients/{client.Id}/scopes", null, new { scopes = new[] { "stock.read" } })).StatusCode);
        client = await OkAsync<ClientDto>(HttpMethod.Put, $"/api/clients/{client.Id}/scopes", client.ETag, new { scopes = new[] { "stock.read", "usage.read" } });
        Assert.Equal(["stock.read", "usage.read"], client.Scopes);
        await AssertProblemAsync(await SendAsync(HttpMethod.Put, $"/api/clients/{client.Id}/scopes", client.ETag, new { scopes = new[] { "rocket.launch" } }),
            HttpStatusCode.BadRequest, "scope.unknown");

        var stale = client.ETag;
        client = await OkAsync<ClientDto>(HttpMethod.Put, $"/api/clients/{client.Id}/plan", client.ETag, new { planId = 2 });
        Assert.Equal("STANDARD", client.PlanCode);
        await AssertProblemAsync(await SendAsync(HttpMethod.Put, $"/api/clients/{client.Id}/plan", stale, new { planId = 3 }),
            HttpStatusCode.PreconditionFailed, "concurrency.stale");
        await AssertProblemAsync(await SendAsync(HttpMethod.Put, $"/api/clients/{client.Id}/plan", client.ETag, new { planId = 2 }),
            HttpStatusCode.Conflict, "client.plan_unchanged");

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevGateDbContext>();
        Assert.Equal(1, await db.ApiClientSubscriptions.CountAsync(s => s.ApiClientId == client.Id && s.IsActive)); // one active plan

        var audit = await AuditAsync(client.Id);
        Assert.Equal([AdminAuditAction.PlanChanged, AdminAuditAction.ScopesChanged, AdminAuditAction.ClientCreated], audit.Select(a => a.Action));
        Assert.Contains("\"added\":[\"stock.read\",\"usage.read\"]", audit[1].Details);
        Assert.All(audit, a => Assert.Equal(_adminId, a.ActorId));
    }

    [Fact]
    public async Task AnIssuedKey_IsShownOnce_AndIsNowhereElse_OnlyItsHmacIsStored()
    {
        var client = await CreateAsync();

        var response = await SendAsync(HttpMethod.Post, $"/api/clients/{client.Id}/keys", null, new { expiresAtUtc = (DateTimeOffset?)null });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var issued = (await response.Content.ReadFromJsonAsync<IssuedKeyDto>(Json))!;
        Assert.Matches(KeyShape(), issued.ApiKey);
        Assert.True(ApiKeyFormat.TryParse(issued.ApiKey, out var keyId, out var secret));
        Assert.Equal((keyId, CredentialStatus.Active), (issued.Key.KeyId, issued.Key.Status));
        Assert.InRange(issued.Key.ExpiresAtUtc!.Value, DateTimeOffset.UtcNow.AddDays(364), DateTimeOffset.UtcNow.AddDays(366)); // default 365 days

        // Never again: not in the key list, not in the audit trail.
        var keys = await _admin.GetStringAsync($"/api/clients/{client.Id}/keys");
        var audit = await _admin.GetStringAsync($"/api/clients/{client.Id}/audit");
        Assert.DoesNotContain(secret, keys);
        Assert.DoesNotContain(secret, audit);
        Assert.Contains($"fsk_{keyId}_…{secret[^4..]}", keys);

        // In the database only HMAC-SHA256(secret, pepper) and the 4-character hint.
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevGateDbContext>();
        var stored = await db.ApiCredentials.AsNoTracking().SingleAsync(c => c.KeyId == keyId);
        Assert.True(ApiKeyFormat.Verify(secret, stored.SecretHash, ForgeSuiteApiFactory.TestPepper));
        Assert.Equal(secret[^4..], stored.Hint);
        Assert.False(await db.AdminAuditRecords.AnyAsync(a => a.Details.Contains(secret)));
    }

    [Fact]
    public async Task Revoke_StopsAKey_Once()
    {
        var client = await CreateAsync();
        var issued = await IssueAsync(client.Id);

        var revoked = await OkAsync<ApiKeyDto>(HttpMethod.Post, $"/api/clients/{client.Id}/keys/{issued.Key.KeyId}/revoke", null, new { reason = "Leaked" });

        Assert.Equal((CredentialStatus.Revoked, "Leaked"), (revoked.Status, revoked.RevokeReason));
        await AssertProblemAsync(await SendAsync(HttpMethod.Post, $"/api/clients/{client.Id}/keys/{issued.Key.KeyId}/revoke", null, new { reason = (string?)null }),
            HttpStatusCode.Conflict, "key.already_revoked");
        await AssertProblemAsync(await SendAsync(HttpMethod.Post, $"/api/clients/{client.Id}/keys/NOSUCHKEY000/revoke", null, new { reason = (string?)null }),
            HttpStatusCode.NotFound, "key.not_found");
    }

    [Fact]
    public async Task TwoAdminsRevokingTheSameKeyAtOnce_OneWins()
    {
        var client = await CreateAsync();
        var issued = await IssueAsync(client.Id);

        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            SendAsync(HttpMethod.Post, $"/api/clients/{client.Id}/keys/{issued.Key.KeyId}/revoke", null, new { reason = "race" })));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict); // already revoked, or the row version
        Assert.Single(await AuditAsync(client.Id), a => a.Action == AdminAuditAction.KeyRevoked);
    }

    [Fact]
    public async Task Rotate_IssuesANewKey_AndTheOldOneRetiresAfterTheGracePeriod()
    {
        var client = await CreateAsync();
        var old = await IssueAsync(client.Id);

        var response = await SendAsync(HttpMethod.Post, $"/api/clients/{client.Id}/keys/{old.Key.KeyId}/rotate", null, new { graceHours = 2 });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var replacement = (await response.Content.ReadFromJsonAsync<IssuedKeyDto>(Json))!;
        Assert.NotEqual(old.ApiKey, replacement.ApiKey);
        var keys = await _admin.GetFromJsonAsync<List<ApiKeyDto>>($"/api/clients/{client.Id}/keys", Json);
        var retiring = keys!.Single(k => k.KeyId == old.Key.KeyId);
        Assert.Equal((CredentialStatus.Retiring, replacement.Key.KeyId), (retiring.Status, retiring.ReplacedByKeyId));
        Assert.InRange(retiring.ExpiresAtUtc!.Value, DateTimeOffset.UtcNow.AddHours(1.9), DateTimeOffset.UtcNow.AddHours(2.1));

        await AssertProblemAsync(await SendAsync(HttpMethod.Post, $"/api/clients/{client.Id}/keys/{replacement.Key.KeyId}/rotate", null, new { graceHours = 500 }),
            HttpStatusCode.BadRequest, "key.grace_invalid");
        Assert.Contains((await AuditAsync(client.Id)), a => a.Action == AdminAuditAction.KeyRotated);
    }

    [Fact]
    public async Task ADeactivatedClient_GetsNoNewKeys()
    {
        var client = await CreateAsync();
        client = await OkAsync<ClientDto>(HttpMethod.Post, $"/api/clients/{client.Id}/deactivate", null, null);
        Assert.False(client.IsActive);

        await AssertProblemAsync(await SendAsync(HttpMethod.Post, $"/api/clients/{client.Id}/keys", null, new { expiresAtUtc = (DateTimeOffset?)null }),
            HttpStatusCode.Conflict, "client.inactive");
        await AssertProblemAsync(
            await SendAsync(HttpMethod.Post, $"/api/clients/{client.Id}/keys", null, new { expiresAtUtc = DateTimeOffset.UtcNow.AddYears(5) }),
            HttpStatusCode.Conflict, "client.inactive");
        Assert.Equal(AdminAuditAction.ClientDeactivated, (await AuditAsync(client.Id))[0].Action);
    }

    [Fact]
    public async Task TheAuditTrail_KeepsTheRequestsCorrelationId()
    {
        var client = await CreateAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/clients/{client.Id}/keys") { Content = JsonContent.Create(new { expiresAtUtc = (DateTimeOffset?)null }) };
        request.Headers.Add("X-Correlation-ID", "audit-trace-42");
        Assert.Equal(HttpStatusCode.Created, (await _admin.SendAsync(request)).StatusCode);

        var issuedRecord = (await AuditAsync(client.Id)).First(a => a.Action == AdminAuditAction.KeyIssued);
        Assert.Equal("audit-trace-42", issuedRecord.CorrelationId);
    }

    [Fact]
    public async Task NoSecret_EverReachesTheLogs()
    {
        var logs = new CapturingLoggerProvider();
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureLogging(l => l.AddProvider(logs).SetMinimumLevel(LogLevel.Trace)));
        using var admin = host.CreateClient();
        admin.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", factory.Tokens.Create("devgate-admin", Roles.Admin));

        var created = await (await admin.PostAsJsonAsync("/api/clients", NewClient())).Content.ReadFromJsonAsync<ClientDto>(Json);
        var issued = await (await admin.PostAsJsonAsync($"/api/clients/{created!.Id}/keys", new { expiresAtUtc = (DateTimeOffset?)null }))
            .Content.ReadFromJsonAsync<IssuedKeyDto>(Json);
        await admin.PostAsJsonAsync($"/api/clients/{created.Id}/keys/{issued!.Key.KeyId}/rotate", new { graceHours = 1 });
        ApiKeyFormat.TryParse(issued.ApiKey, out _, out var secret);

        Assert.NotEmpty(logs.Lines); // the capture works (requests, EF commands at Trace)
        Assert.DoesNotContain(logs.Lines, line => line.Contains(secret!, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("too-short")]
    public void OutsideDevelopment_TheApiWontStart_WithoutAProperPepper(string pepper)
    {
        using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("DevGate:KeyPepper", pepper));

        var error = Assert.ThrowsAny<Exception>(() => host.CreateClient()); // starting the host runs ValidateOnStart
        Assert.Contains("DevGate:KeyPepper", error.ToString());
    }

    [Fact]
    public async Task ReferenceData_ComesFromTheMigration()
    {
        var scopes = await _admin.GetFromJsonAsync<List<ApiScopeDto>>("/api/scopes", Json);
        var plans = await _admin.GetFromJsonAsync<List<SubscriptionPlanDto>>("/api/plans", Json);

        Assert.Equal(["incidents.create", "requests.read", "stock.read", "stock.reserve", "usage.read"], scopes!.Select(s => s.Name));
        // Ids from 900 are test-only rows (ExternalApiTests adds a 3-per-hour plan to reach a limit without waiting).
        Assert.Equal([("FREE", 60), ("STANDARD", 600), ("ENTERPRISE", 3000)], plans!.Where(p => p.Id < 900).Select(p => (p.Code, p.PermitLimit)));
    }

    // ---------- helpers ----------

    private async Task<ClientDto> CreateAsync(string? name = null)
    {
        var response = await _admin.PostAsJsonAsync("/api/clients", NewClient(name));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ClientDto>(Json))!;
    }

    private async Task<IssuedKeyDto> IssueAsync(Guid clientId)
    {
        var response = await SendAsync(HttpMethod.Post, $"/api/clients/{clientId}/keys", null, new { expiresAtUtc = (DateTimeOffset?)null });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<IssuedKeyDto>(Json))!;
    }

    private async Task<List<AdminAuditRecordDto>> AuditAsync(Guid clientId) =>
        (await _admin.GetFromJsonAsync<List<AdminAuditRecordDto>>($"/api/clients/{clientId}/audit", Json))!;

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string? ifMatch, object? body)
    {
        var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        if (ifMatch is not null)
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        return _admin.SendAsync(request);
    }

    private async Task<T> OkAsync<T>(HttpMethod method, string url, string? ifMatch, object? body)
    {
        var response = await SendAsync(method, url, ifMatch, body);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }
}
