using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Idempotency;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.Modules.StockPilot;
using ForgeSuite.Modules.StockPilot.Api.Contracts;
using ForgeSuite.Modules.StockPilot.Application;
using ForgeSuite.Modules.StockPilot.Domain;
using ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.IntegrationTests.StockPilot;

/// <summary>
/// Phase 2 · P2-5b (ADR-016): the reservation expiry job and the idempotency purge. The test host switches both jobs
/// off (ForgeSuiteApiFactory); these tests run them explicitly, and one starts a host with the timer on.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class BackgroundJobTests(ForgeSuiteApiFactory factory)
{
    private const int Each = 1;
    private const string Subject = "jobs-operator";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _operator = factory.CreateClientAs(Subject, Roles.Requester, Roles.InventoryOperator);

    // ---------- reservation expiry ----------

    [Fact]
    public async Task TheExpiryJob_EndsOnlyWhatIsDue_AndGivesTheStockBack()
    {
        var (product, warehouse) = await SetUpAsync(onHand: 10);
        var due = await ReserveAsync(product, warehouse, 2, DateTimeOffset.UtcNow.AddHours(1));
        var later = await ReserveAsync(product, warehouse, 3, DateTimeOffset.UtcNow.AddHours(1));
        var forever = await ReserveAsync(product, warehouse, 4, expiresAtUtc: null);
        await MakeOverdueAsync(due);

        await RunExpiryAsync();

        var expired = await GetAsync(due);
        Assert.Equal(ReservationStatus.Expired, expired.Status);
        Assert.Equal(expired.ActorId, expired.ClosedById); // the job closes it in the name of whoever made it
        Assert.Equal([MovementType.Reserve, MovementType.Expire], expired.Movements.Select(m => m.Type));
        Assert.Equal((ReservationStatus.Active, ReservationStatus.Active), ((await GetAsync(later)).Status, (await GetAsync(forever)).Status));
        Assert.Equal((10m, 7m), await BalanceAsync(product, warehouse));
    }

    [Fact]
    public async Task TwoJobsAtOnce_LikeTwoApiInstances_ExpireEachReservationOnce()
    {
        var (product, warehouse) = await SetUpAsync(onHand: 100);
        var ids = new List<Guid>();
        for (var i = 0; i < 20; i++)
            ids.Add(await ReserveAsync(product, warehouse, 1, DateTimeOffset.UtcNow.AddHours(1)));
        await MakeOverdueAsync([.. ids]);

        await Task.WhenAll(RunExpiryAsync(batchSize: 5), RunExpiryAsync(batchSize: 5));

        Assert.All(await Task.WhenAll(ids.Select(GetAsync)), r => Assert.Equal(ReservationStatus.Expired, r.Status));
        Assert.Equal(20, (await HistoryAsync(product)).Count(m => m.Type == MovementType.Expire)); // 20, not up to 40
        Assert.Equal((100m, 0m), await BalanceAsync(product, warehouse));
    }

    [Fact]
    public async Task TheJobAndPeopleReleasing_AtTheSameMoment_EndEachReservationOnce()
    {
        var (product, warehouse) = await SetUpAsync(onHand: 100);
        var ids = new List<Guid>();
        for (var i = 0; i < 10; i++)
            ids.Add(await ReserveAsync(product, warehouse, 1, DateTimeOffset.UtcNow.AddHours(1)));
        await MakeOverdueAsync([.. ids]);

        var releases = ids.Select(id => _operator.SendAsync(Post($"/api/inventory/reservations/{id}/release"))).ToList();
        await Task.WhenAll(RunExpiryAsync(), Task.WhenAll(releases));

        var reservations = await Task.WhenAll(ids.Select(GetAsync));
        Assert.All(reservations, r => Assert.Contains(r.Status, new[] { ReservationStatus.Expired, ReservationStatus.Released }));
        Assert.All(reservations, r => Assert.Equal(2, r.Movements.Count)); // Reserve + exactly one ending
        Assert.Equal((100m, 0m), await BalanceAsync(product, warehouse));
    }

    [Fact]
    public async Task ExpiringTooEarly_IsNotDue_IncludingAReservationWithNoExpiry()
    {
        var (product, warehouse) = await SetUpAsync(onHand: 10);
        var forever = await ReserveAsync(product, warehouse, 1, expiresAtUtc: null);
        var later = await ReserveAsync(product, warehouse, 1, DateTimeOffset.UtcNow.AddHours(1));

        using var scope = factory.Services.CreateScope();
        var ledger = scope.ServiceProvider.GetRequiredService<IStockLedger>();
        var noExpiry = await Assert.ThrowsAsync<DomainRuleViolationException>(() =>
            ledger.CloseReservationAsync(forever, ReservationStatus.Expired, Guid.NewGuid(), DateTimeOffset.UtcNow, CancellationToken.None));
        var notYet = await Assert.ThrowsAsync<DomainRuleViolationException>(() =>
            ledger.CloseReservationAsync(later, ReservationStatus.Expired, Guid.NewGuid(), DateTimeOffset.UtcNow, CancellationToken.None));

        Assert.Equal(("reservation.not_due", "This reservation has no expiry."), (noExpiry.Code, noExpiry.Message));
        Assert.Equal("reservation.not_due", notYet.Code);
        Assert.Equal((10m, 2m), await BalanceAsync(product, warehouse));
    }

    [Fact]
    public async Task WithTheTimerOn_TheJobRunsByItself()
    {
        var (product, warehouse) = await SetUpAsync(onHand: 5);
        var id = await ReserveAsync(product, warehouse, 2, DateTimeOffset.UtcNow.AddHours(1));
        await MakeOverdueAsync(id);

        // A second host on the same database with the expiry job switched on and a short interval. Disposing it at the
        // end stops the job, so it can't touch the tests that run after this one.
        await using var withJob = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting($"{StockPilotModule.ReservationExpirySection}:Enabled", "true");
            builder.UseSetting($"{StockPilotModule.ReservationExpirySection}:Interval", "00:00:00.200");
        });
        using var client = withJob.CreateClient(); // starts the host, and with it the job
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            factory.Tokens.Create(Subject, Roles.Requester, Roles.InventoryOperator));

        var status = ReservationStatus.Active;
        for (var attempt = 0; attempt < 50 && status == ReservationStatus.Active; attempt++)
        {
            await Task.Delay(200);
            status = (await client.GetFromJsonAsync<StockReservationDto>($"/api/inventory/reservations/{id}", Json))!.Status;
        }

        Assert.Equal(ReservationStatus.Expired, status);
        Assert.Equal((5m, 0m), await BalanceAsync(product, warehouse));
    }

    // ---------- idempotency purge ----------

    [Fact]
    public async Task ThePurge_DeletesOnlyExpiredKeys_InBatches()
    {
        var (product, warehouse) = await SetUpAsync(onHand: 0);
        var oldKeys = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid().ToString()).ToList();
        var liveKey = Guid.NewGuid().ToString();
        foreach (var key in oldKeys.Append(liveKey))
            Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(product, warehouse, 1, key)).StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StockPilotDbContext>();
        await db.Set<IdempotencyRecord>().Where(r => oldKeys.Contains(r.Key))
            .ExecuteUpdateAsync(x => x.SetProperty(r => r.ExpiresAtUtc, DateTimeOffset.UtcNow.AddSeconds(-1)));

        var purged = await scope.ServiceProvider.GetRequiredService<PurgeIdempotencyRecords<StockPilotDbContext>>()
            .RunOnceAsync(batchSize: 2, CancellationToken.None);

        Assert.True(purged >= 5, $"purged {purged}");          // 3 batches of at most 2 (other tests may add more)
        var remaining = await db.Set<IdempotencyRecord>().Where(r => oldKeys.Contains(r.Key) || r.Key == liveKey).Select(r => r.Key).ToListAsync();
        Assert.Equal([liveKey], remaining);
    }

    // ---------- helpers ----------

    private async Task RunExpiryAsync(int batchSize = 100)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ExpireReservations>().RunAsync(batchSize, CancellationToken.None);
    }

    private static HttpRequestMessage Post(string url, object? body = null) => new(HttpMethod.Post, url)
    {
        Content = body is null ? null : JsonContent.Create(body),
        Headers = { { IdempotencyKey.HeaderName, Guid.NewGuid().ToString() } },
    };

    private Task<HttpResponseMessage> ReceiveAsync(Guid product, Guid warehouse, decimal quantity, string key)
    {
        var request = Post("/api/inventory/receipts", new { productId = product, warehouseId = warehouse, quantity });
        request.Headers.Remove(IdempotencyKey.HeaderName);
        request.Headers.Add(IdempotencyKey.HeaderName, key);
        return _operator.SendAsync(request);
    }

    private async Task<Guid> ReserveAsync(Guid product, Guid warehouse, decimal quantity, DateTimeOffset? expiresAtUtc)
    {
        var response = await _operator.SendAsync(Post("/api/inventory/reservations",
            new { productId = product, warehouseId = warehouse, quantity, expiresAtUtc }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<StockReservationDto>(Json))!.Id;
    }

    private async Task MakeOverdueAsync(params Guid[] ids)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StockPilotDbContext>();
        Assert.Equal(ids.Length, await db.StockReservations.Where(r => ids.Contains(r.Id))
            .ExecuteUpdateAsync(x => x.SetProperty(r => r.ExpiresAtUtc, DateTimeOffset.UtcNow.AddSeconds(-1))));
    }

    private async Task<StockReservationDto> GetAsync(Guid id) =>
        (await _operator.GetFromJsonAsync<StockReservationDto>($"/api/inventory/reservations/{id}", Json))!;

    private async Task<(Guid Product, Guid Warehouse)> SetUpAsync(decimal onHand)
    {
        var token = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var product = await _operator.PostAsJsonAsync("/api/products",
            new { sku = $"JOB-{token}", name = $"Item {token}", categoryId = 1, unitOfMeasureId = Each, reorderThreshold = 0 });
        var warehouse = await _operator.PostAsJsonAsync("/api/warehouses", new { code = $"J-{token}", name = "Jobs warehouse" });
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (product.StatusCode, warehouse.StatusCode));
        var ids = ((await product.Content.ReadFromJsonAsync<ProductDto>(Json))!.Id, (await warehouse.Content.ReadFromJsonAsync<WarehouseDto>(Json))!.Id);
        if (onHand > 0)
            Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(ids.Item1, ids.Item2, onHand, Guid.NewGuid().ToString())).StatusCode);
        return ids;
    }

    private async Task<(decimal OnHand, decimal Reserved)> BalanceAsync(Guid product, Guid warehouse)
    {
        var balance = Assert.Single((await _operator.GetFromJsonAsync<PagedResult<InventoryBalanceDto>>(
            $"/api/inventory/balances?productId={product}&warehouseId={warehouse}", Json))!.Items);
        return (balance.QuantityOnHand, balance.QuantityReserved);
    }

    private async Task<IReadOnlyList<StockMovementDto>> HistoryAsync(Guid product) =>
        (await _operator.GetFromJsonAsync<PagedResult<StockMovementDto>>($"/api/inventory/movements?productId={product}&pageSize=100", Json))!.Items;
}
