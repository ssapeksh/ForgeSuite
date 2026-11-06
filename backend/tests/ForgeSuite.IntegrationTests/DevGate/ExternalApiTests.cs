using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.Modules.Core.Infrastructure.Persistence;
using ForgeSuite.Modules.DevGate.Api.Contracts;
using ForgeSuite.Modules.DevGate.Domain;
using ForgeSuite.Modules.DevGate.Infrastructure.Persistence;
using ForgeSuite.Modules.StockPilot.Api.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ForgeSuite.IntegrationTests.DevGate;

/// <summary>
/// Phase 4 · P4-2 (ADR-018): the external API. API keys in X-Api-Key, one 401 for every refused key, scopes (403),
/// per-client rate limits (429 + Retry-After), and the two schemes never standing in for each other.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ExternalApiTests(ForgeSuiteApiFactory factory) : IAsyncLifetime
{
    private const string WhoAmI = "/external/v1/whoami";
    private const string Balances = "/external/v1/stock/balances";
    private const int ThreePerHourPlan = 901; // inserted below: a limit a test can reach without waiting for a window
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _admin = factory.CreateClientAs("external-admin", Roles.Admin);
    private Guid _adminId;

    public async Task InitializeAsync()
    {
        _adminId = (await _admin.GetFromJsonAsync<JsonElement>("/api/users/me", Json)).GetProperty("id").GetGuid();
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DevGateDbContext>().Database.ExecuteSqlRawAsync(
            $"""
             IF NOT EXISTS (SELECT 1 FROM devgate.RateLimitPolicies WHERE Id = {ThreePerHourPlan})
                 INSERT devgate.RateLimitPolicies (Id, Code, Algorithm, PermitLimit, WindowSeconds, IsActive)
                 VALUES ({ThreePerHourPlan}, 'TEST-3-PER-HOUR', 'FixedWindow', 3, 3600, 1);
             IF NOT EXISTS (SELECT 1 FROM devgate.SubscriptionPlans WHERE Id = {ThreePerHourPlan})
                 INSERT devgate.SubscriptionPlans (Id, Code, Name, RateLimitPolicyId, MonthlyQuota, IsActive)
                 VALUES ({ThreePerHourPlan}, 'TEST', 'Test: 3 per hour', {ThreePerHourPlan}, NULL, 1);
             """);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task AValidKey_SeesItsClient_KeyHintScopesAndLimit_ButNeverItsSecret()
    {
        var (client, issued) = await ClientWithKeyAsync(ExternalScopes.StockRead, ExternalScopes.UsageRead);

        var response = await KeyClient(issued.ApiKey).GetAsync(WhoAmI);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        var me = JsonSerializer.Deserialize<ExternalWhoAmIDto>(body, Json)!;
        Assert.Equal((client.Id, client.Name, $"fsk_{issued.Key.KeyId}_…{issued.ApiKey[^4..]}", "FREE"), (me.ClientId, me.ClientName, me.Key, me.Plan));
        Assert.Equal(["stock.read", "usage.read"], me.Scopes);
        Assert.Equal((RateLimitAlgorithm.FixedWindow, 60, 60), (me.RateLimit.Algorithm, me.RateLimit.PermitLimit, me.RateLimit.WindowSeconds));
        Assert.DoesNotContain(issued.ApiKey[^43..], body);
    }

    /// <summary>Decision 3a: whatever is wrong with the key, the caller gets the same answer; only the log knows why.</summary>
    [Fact]
    public async Task EveryRefusedKey_Gets401_WithTheSameAnswer_AndTheApiKeyChallenge()
    {
        var (revokedClient, revoked) = await ClientWithKeyAsync();
        await PostAsync($"/api/clients/{revokedClient.Id}/keys/{revoked.Key.KeyId}/revoke", new { reason = "test" });
        var (_, expired) = await ClientWithKeyAsync();
        await SetExpiryAsync(expired.Key.KeyId, DateTimeOffset.UtcNow.AddMinutes(-1));
        var (retiredClient, retired) = await ClientWithKeyAsync();
        await PostAsync($"/api/clients/{retiredClient.Id}/keys/{retired.Key.KeyId}/rotate", new { graceHours = 1 });
        await SetExpiryAsync(retired.Key.KeyId, DateTimeOffset.UtcNow.AddMinutes(-1)); // its grace period is over
        var (inactiveClient, ofInactiveClient) = await ClientWithKeyAsync();
        await PostAsync($"/api/clients/{inactiveClient.Id}/deactivate", null);
        var (_, good) = await ClientWithKeyAsync();
        ApiKeyFormat.TryParse(good.ApiKey, out var goodId, out _);

        var cases = new Dictionary<string, string?>
        {
            ["no header"] = null,
            ["malformed"] = "fsk_tooshort",
            ["a bearer token's worth of junk"] = "Bearer abc.def.ghi",
            ["unknown key id"] = ApiKeyFormat.Generate(ForgeSuiteApiFactory.TestPepper).Plaintext,
            ["right id, wrong secret"] = $"fsk_{goodId}_{new string('x', 43)}",
            ["revoked"] = revoked.ApiKey,
            ["expired"] = expired.ApiKey,
            ["rotated, grace over"] = retired.ApiKey,
            ["client deactivated"] = ofInactiveClient.ApiKey,
        };

        var bodies = new HashSet<string>();
        foreach (var (name, key) in cases)
        {
            var response = await KeyClient(key).GetAsync(WhoAmI);
            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{name}: {(int)response.StatusCode}");
            Assert.Contains(response.Headers.WwwAuthenticate, h => h.Scheme == ExternalApi.Scheme);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("api_key.invalid", problem.RootElement.GetProperty("code").GetString());
            bodies.Add(problem.RootElement.GetProperty("detail").GetString()!);
        }

        Assert.Single(bodies);
        Assert.Equal(HttpStatusCode.OK, (await KeyClient(good.ApiKey).GetAsync(WhoAmI)).StatusCode); // and the good one works
    }

    [Fact]
    public async Task ARotatedKey_KeepsWorkingThroughItsGracePeriod_BesideItsReplacement()
    {
        var (client, old) = await ClientWithKeyAsync();
        var replacement = await (await PostAsync($"/api/clients/{client.Id}/keys/{old.Key.KeyId}/rotate", new { graceHours = 2 }))
            .Content.ReadFromJsonAsync<IssuedKeyDto>(Json);

        Assert.Equal(HttpStatusCode.OK, (await KeyClient(old.ApiKey).GetAsync(WhoAmI)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await KeyClient(replacement!.ApiKey).GetAsync(WhoAmI)).StatusCode);
    }

    [Fact]
    public async Task DeactivatingAClient_StopsItsKeysAtOnce_AndReactivatingBringsThemBack()
    {
        var (client, issued) = await ClientWithKeyAsync();
        var caller = KeyClient(issued.ApiKey);
        Assert.Equal(HttpStatusCode.OK, (await caller.GetAsync(WhoAmI)).StatusCode);

        await PostAsync($"/api/clients/{client.Id}/deactivate", null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await caller.GetAsync(WhoAmI)).StatusCode); // no cache (decision 2a)

        await PostAsync($"/api/clients/{client.Id}/reactivate", null);
        Assert.Equal(HttpStatusCode.OK, (await caller.GetAsync(WhoAmI)).StatusCode);
    }

    [Fact]
    public async Task AMissingScope_Gets403_NamingIt_AndGrantingItOpensTheEndpoint()
    {
        var (client, issued) = await ClientWithKeyAsync(ExternalScopes.UsageRead);
        var caller = KeyClient(issued.ApiKey);

        var refused = await caller.GetAsync(Balances);

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        using (var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync()))
        {
            Assert.Equal("scope.missing", problem.RootElement.GetProperty("code").GetString());
            Assert.Equal(["stock.read"], problem.RootElement.GetProperty("requiredScopes").EnumerateArray().Select(s => s.GetString()));
        }

        await SetScopesAsync(client.Id, ExternalScopes.UsageRead, ExternalScopes.StockRead);
        Assert.Equal(HttpStatusCode.OK, (await caller.GetAsync(Balances)).StatusCode); // read fresh on the next call
    }

    [Fact]
    public async Task AKeyInTheQueryString_IsRefused_With400_EvenAlongsideTheHeader()
    {
        var (_, issued) = await ClientWithKeyAsync(ExternalScopes.StockRead);

        foreach (var url in new[] { $"{WhoAmI}?api_key={issued.ApiKey}", $"{Balances}?sku=X&key={issued.ApiKey}" })
        {
            var response = await KeyClient(issued.ApiKey).GetAsync(url);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("api_key.in_query", problem.RootElement.GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task TheSchemesDontCross_ATokenOpensNoExternalEndpoint_AndAKeyNoInternalOne()
    {
        var (_, issued) = await ClientWithKeyAsync(ExternalScopes.StockRead);

        var tokenOnExternal = await _admin.GetAsync(WhoAmI); // an Active admin's valid token
        Assert.Equal(HttpStatusCode.Unauthorized, tokenOnExternal.StatusCode);
        Assert.Contains(tokenOnExternal.Headers.WwwAuthenticate, h => h.Scheme == ExternalApi.Scheme);

        var keyOnInternal = await KeyClient(issued.ApiKey).GetAsync("/api/inventory/balances");
        Assert.Equal(HttpStatusCode.Unauthorized, keyOnInternal.StatusCode);
        Assert.Contains(keyOnInternal.Headers.WwwAuthenticate, h => h.Scheme == "Bearer");
    }

    [Fact]
    public async Task OverTheLimit_Gets429_WithRetryAfter_OtherClientsCarryOn_AndAPlanChangeAppliesAtOnce()
    {
        var (limited, key) = await ClientWithKeyAsync();
        limited = await ChangePlanAsync(limited, ThreePerHourPlan);
        var (_, otherKey) = await ClientWithKeyAsync();
        var caller = KeyClient(key.ApiKey);

        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.OK, (await caller.GetAsync(WhoAmI)).StatusCode);
        var refused = await caller.GetAsync(WhoAmI);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        var retryAfter = refused.Headers.RetryAfter?.Delta;
        Assert.NotNull(retryAfter);
        Assert.InRange(retryAfter.Value.TotalSeconds, 1, 3600);
        using (var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync()))
            Assert.Equal(("rate_limit.exceeded", 3), (problem.RootElement.GetProperty("code").GetString(), problem.RootElement.GetProperty("permitLimit").GetInt32()));

        Assert.Equal(HttpStatusCode.OK, (await KeyClient(otherKey.ApiKey).GetAsync(WhoAmI)).StatusCode); // its own counter

        await ChangePlanAsync(limited, SubscriptionPlan.FreeId);
        Assert.Equal(HttpStatusCode.OK, (await caller.GetAsync(WhoAmI)).StatusCode); // a new limit, a new counter
    }

    [Fact]
    public async Task ABrandNewKey_SharesItsClientsCounter_SoRotatingDoesntDoubleTheLimit()
    {
        var (client, first) = await ClientWithKeyAsync();
        await ChangePlanAsync(client, ThreePerHourPlan);
        var second = await (await PostAsync($"/api/clients/{client.Id}/keys/{first.Key.KeyId}/rotate", new { graceHours = 1 }))
            .Content.ReadFromJsonAsync<IssuedKeyDto>(Json);

        var statuses = new List<HttpStatusCode>();
        foreach (var key in new[] { first.ApiKey, second!.ApiKey, first.ApiKey, second.ApiKey })
            statuses.Add((await KeyClient(key).GetAsync(WhoAmI)).StatusCode);

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], statuses);
    }

    [Fact]
    public async Task StockBalances_ShowWhatIsAvailable_ForActiveProductsInActiveWarehouses_BySkuAndCode()
    {
        var operatorClient = factory.CreateClientAs("external-stock-operator", Roles.InventoryOperator);
        var token = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var warehouse = await CreateAsync<WarehouseDto>(operatorClient, "/api/warehouses", new { code = $"EXT-{token}", name = "External test" });
        var emptied = await CreateAsync<WarehouseDto>(operatorClient, "/api/warehouses", new { code = $"EXZ-{token}", name = "Closing" });
        var product = await CreateAsync<ProductDto>(operatorClient, "/api/products",
            new { sku = $"EXT-{token}", name = "Partner item", categoryId = 1, unitOfMeasureId = 1, reorderThreshold = 0 });
        var discontinued = await CreateAsync<ProductDto>(operatorClient, "/api/products",
            new { sku = $"EXD-{token}", name = "Old item", categoryId = 1, unitOfMeasureId = 1, reorderThreshold = 0 });

        await StockCommandAsync(operatorClient, "receipts", new { productId = product.Id, warehouseId = warehouse.Id, quantity = 10 });
        await StockCommandAsync(operatorClient, "reservations", new { productId = product.Id, warehouseId = warehouse.Id, quantity = 3 });
        await StockCommandAsync(operatorClient, "receipts", new { productId = discontinued.Id, warehouseId = warehouse.Id, quantity = 5 });
        await StockCommandAsync(operatorClient, "receipts", new { productId = product.Id, warehouseId = emptied.Id, quantity = 1 });
        await StockCommandAsync(operatorClient, "issues", new { productId = product.Id, warehouseId = emptied.Id, quantity = 1 });
        Assert.Equal(HttpStatusCode.OK, (await operatorClient.PostAsync($"/api/products/{discontinued.Id}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await operatorClient.PostAsync($"/api/warehouses/{emptied.Id}/deactivate", null)).StatusCode);

        var (_, issued) = await ClientWithKeyAsync(ExternalScopes.StockRead);
        var caller = KeyClient(issued.ApiKey);

        var bySku = await caller.GetStringAsync($"{Balances}?sku= ext-{token.ToLowerInvariant()} ");
        var page = JsonSerializer.Deserialize<PagedResult<ExternalStockBalanceDto>>(bySku, Json)!;
        var row = Assert.Single(page.Items); // the closed warehouse's (empty) row isn't listed
        Assert.Equal(($"EXT-{token}", warehouse.Code, 7m), (row.Sku, row.WarehouseCode, row.QuantityAvailable)); // 10 on hand, 3 reserved
        Assert.DoesNotContain("quantityOnHand", bySku);
        Assert.DoesNotContain("productId", bySku);

        var byWarehouse = await caller.GetFromJsonAsync<PagedResult<ExternalStockBalanceDto>>($"{Balances}?warehouse={warehouse.Code}", Json);
        Assert.Equal([$"EXT-{token}"], byWarehouse!.Items.Select(i => i.Sku)); // the discontinued product isn't either

        Assert.Equal(HttpStatusCode.BadRequest, (await caller.GetAsync($"{Balances}?pageSize=101")).StatusCode);
    }

    [Fact]
    public async Task KeyCallers_AreNotUsers_NoAccountIsEverCreatedForThem()
    {
        var (_, issued) = await ClientWithKeyAsync(ExternalScopes.StockRead);
        var before = await CountUsersAsync();

        await KeyClient(issued.ApiKey).GetAsync(WhoAmI);
        await KeyClient(issued.ApiKey).GetAsync(Balances);

        Assert.Equal(before, await CountUsersAsync());
    }

    [Fact]
    public async Task LastUsed_IsRecorded_AtMostOnceAMinute()
    {
        var (_, issued) = await ClientWithKeyAsync();
        var caller = KeyClient(issued.ApiKey);

        await caller.GetAsync(WhoAmI);
        var first = await LastUsedAsync(issued.Key.KeyId);
        Assert.NotNull(first);
        await caller.GetAsync(WhoAmI);
        Assert.Equal(first, await LastUsedAsync(issued.Key.KeyId)); // within the minute: no write

        var longAgo = DateTimeOffset.UtcNow.AddMinutes(-5);
        await WithDbAsync(db => db.ApiCredentials.Where(c => c.KeyId == issued.Key.KeyId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.LastUsedAtUtc, longAgo)));
        await caller.GetAsync(WhoAmI);
        Assert.True(await LastUsedAsync(issued.Key.KeyId) > longAgo.AddMinutes(4));
    }

    [Fact]
    public async Task NoSecret_ReachesTheLogs_WhenKeysAreUsed_ButTheRefusalReasonDoes()
    {
        var (_, issued) = await ClientWithKeyAsync();
        ApiKeyFormat.TryParse(issued.ApiKey, out var keyId, out var secret);
        var logs = new CapturingLoggerProvider();
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureLogging(l => l.AddProvider(logs).SetMinimumLevel(LogLevel.Trace)));

        foreach (var key in new[] { issued.ApiKey, $"fsk_{keyId}_{new string('y', 43)}", issued.ApiKey[..^1] })
        {
            using var caller = host.CreateClient();
            caller.DefaultRequestHeaders.Add(ExternalApi.HeaderName, key);
            await caller.GetAsync(WhoAmI);
            await caller.GetAsync(Balances); // 403: no scope
        }

        Assert.NotEmpty(logs.Lines);
        Assert.DoesNotContain(logs.Lines, line => line.Contains(secret!, StringComparison.Ordinal));
        Assert.DoesNotContain(logs.Lines, line => line.Contains(secret![..20], StringComparison.Ordinal));
        Assert.Contains(logs.Lines, line => line.Contains($"API key refused: WrongSecret (key id {keyId})", StringComparison.Ordinal));
        Assert.Contains(logs.Lines, line => line.Contains("API key refused: Malformed (key id -)", StringComparison.Ordinal));
    }

    // ---------- helpers ----------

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
            new { name = $"Ext {Guid.NewGuid():N}"[..20], ownerUserId = _adminId, contactEmail = "dev@partner.example" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var client = (await created.Content.ReadFromJsonAsync<ClientDto>(Json))!;
        if (scopes.Length > 0)
            client = await SetScopesAsync(client.Id, scopes);

        var issued = await PostAsync($"/api/clients/{client.Id}/keys", new { expiresAtUtc = (DateTimeOffset?)null });
        Assert.Equal(HttpStatusCode.Created, issued.StatusCode);
        return (client, (await issued.Content.ReadFromJsonAsync<IssuedKeyDto>(Json))!);
    }

    private async Task<ClientDto> SetScopesAsync(Guid clientId, params string[] scopes)
    {
        var current = await _admin.GetFromJsonAsync<ClientDto>($"/api/clients/{clientId}", Json);
        return await SendOkAsync(HttpMethod.Put, $"/api/clients/{clientId}/scopes", current!.ETag, new { scopes });
    }

    private async Task<ClientDto> ChangePlanAsync(ClientDto client, int planId)
    {
        var current = await _admin.GetFromJsonAsync<ClientDto>($"/api/clients/{client.Id}", Json);
        return await SendOkAsync(HttpMethod.Put, $"/api/clients/{client.Id}/plan", current!.ETag, new { planId });
    }

    private async Task<ClientDto> SendOkAsync(HttpMethod method, string url, string etag, object body)
    {
        var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) };
        request.Headers.TryAddWithoutValidation("If-Match", etag);
        var response = await _admin.SendAsync(request);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<ClientDto>(Json))!;
    }

    private async Task<HttpResponseMessage> PostAsync(string url, object? body)
    {
        var response = await _admin.PostAsync(url, body is null ? null : JsonContent.Create(body));
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return response;
    }

    private Task SetExpiryAsync(string keyId, DateTimeOffset expiresAtUtc) =>
        WithDbAsync(db => db.ApiCredentials.Where(c => c.KeyId == keyId).ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAtUtc, expiresAtUtc)));

    private async Task<DateTimeOffset?> LastUsedAsync(string keyId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<DevGateDbContext>().ApiCredentials
            .Where(c => c.KeyId == keyId).Select(c => c.LastUsedAtUtc).SingleAsync();
    }

    private async Task WithDbAsync(Func<DevGateDbContext, Task<int>> action)
    {
        using var scope = factory.Services.CreateScope();
        Assert.Equal(1, await action(scope.ServiceProvider.GetRequiredService<DevGateDbContext>()));
    }

    private async Task<int> CountUsersAsync()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<CoreDbContext>().AppUsers.CountAsync();
    }

    private static async Task<T> CreateAsync<T>(HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task StockCommandAsync(HttpClient client, string command, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/{command}")
        {
            Content = JsonContent.Create(body),
            Headers = { { "Idempotency-Key", Guid.NewGuid().ToString() } },
        };
        var response = await client.SendAsync(request);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{command}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }
}
