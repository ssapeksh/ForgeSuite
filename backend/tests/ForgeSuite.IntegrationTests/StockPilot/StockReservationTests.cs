using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Idempotency;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.Modules.StockPilot.Api.Contracts;
using ForgeSuite.Modules.StockPilot.Domain;
using ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.IntegrationTests.StockPilot;

/// <summary>Phase 2 · P2-5a: reservations hold stock, can't oversell, and end exactly once.</summary>
[Collection(ApiCollection.Name)]
public sealed class StockReservationTests(ForgeSuiteApiFactory factory)
{
    private const int Each = 1;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _operator = factory.CreateClientAs("reservation-operator", Roles.Requester, Roles.InventoryOperator);
    private readonly HttpClient _requester = factory.CreateClientAs("reservation-requester", Roles.Requester);
    private readonly HttpClient _admin = factory.CreateClientAs("reservation-admin", Roles.Admin);

    [Fact]
    public async Task Reserve_HoldsStock_SoIssuesCantTakeIt()
    {
        var (product, warehouse) = await SetUpAsync(onHand: 10);

        var response = await ReserveAsync(product, warehouse, 4, reference: "REQ-1001");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var reservation = (await response.Content.ReadFromJsonAsync<StockReservationDto>(Json))!;
        Assert.Equal($"/api/inventory/reservations/{reservation.Id}", response.Headers.Location!.AbsolutePath);
        Assert.Equal((ReservationStatus.Active, 4m, "REQ-1001"), (reservation.Status, reservation.Quantity, reservation.Reference));
        var line = Assert.Single(reservation.Movements);
        Assert.Equal((MovementType.Reserve, 10m, 4m, 6m, reservation.Id), (line.Type, line.OnHandAfter, line.ReservedAfter, line.AvailableAfter, line.ReservationId));
        Assert.Equal((10m, 4m), await BalanceAsync(product, warehouse));

        await AssertProblemAsync(await StockAsync("issues", product, warehouse, 7), HttpStatusCode.Conflict, "stock.insufficient");
        Assert.Equal(HttpStatusCode.Created, (await StockAsync("issues", product, warehouse, 6)).StatusCode);
    }

    [Fact]
    public async Task ReservingMoreThanIsAvailable_Is409_AndLeavesNothing()
    {
        var (product, warehouse) = await SetUpAsync(onHand: 3);

        await AssertProblemAsync(await ReserveAsync(product, warehouse, 4), HttpStatusCode.Conflict, "stock.insufficient");

        Assert.Equal((3m, 0m), await BalanceAsync(product, warehouse));
        Assert.Empty((await ListAsync($"productId={product}")).Items);
    }

    [Fact]
    public async Task Release_GivesItBack_AndCanHappenOnlyOnce()
    {
        var (product, warehouse) = await SetUpAsync(onHand: 10);
        var id = await ReserveIdAsync(product, warehouse, 4);

        var released = await ActAsync(id, "release");
        var again = await ActAsync(id, "release");

        Assert.Equal(HttpStatusCode.OK, released.StatusCode);
        var reservation = (await released.Content.ReadFromJsonAsync<StockReservationDto>(Json))!;
        Assert.Equal(ReservationStatus.Released, reservation.Status);
        Assert.NotNull(reservation.ClosedAtUtc);
        Assert.Equal([MovementType.Reserve, MovementType.Release], reservation.Movements.Select(m => m.Type));
        Assert.Equal((10m, 0m), await BalanceAsync(product, warehouse));
        await AssertProblemAsync(again, HttpStatusCode.Conflict, "reservation.not_active");
    }

    [Fact]
    public async Task Consume_TakesTheWholeReservationOutOfStock()
    {
        var (product, warehouse) = await SetUpAsync(onHand: 10);
        var id = await ReserveIdAsync(product, warehouse, 4);

        var consumed = (await (await ActAsync(id, "consume")).Content.ReadFromJsonAsync<StockReservationDto>(Json))!;

        Assert.Equal(ReservationStatus.Consumed, consumed.Status);
        var line = consumed.Movements[^1];
        Assert.Equal((MovementType.Consume, 4m, 6m, 0m), (line.Type, line.Quantity, line.OnHandAfter, line.ReservedAfter));
        Assert.Equal((6m, 0m), await BalanceAsync(product, warehouse));
        await AssertProblemAsync(await ActAsync(id, "release"), HttpStatusCode.Conflict, "reservation.not_active");
    }

    [Fact]
    public async Task PastItsExpiry_ItCantBeConsumed_ButCanStillBeReleased()
    {
        var (product, warehouse) = await SetUpAsync(onHand: 10);
        var id = await ReserveIdAsync(product, warehouse, 4, expiresAtUtc: DateTimeOffset.UtcNow.AddHours(1));
        await MakeOverdueAsync(id); // as if the hour has passed, before the expiry job (P2-5b) ran

        await AssertProblemAsync(await ActAsync(id, "consume"), HttpStatusCode.Conflict, "reservation.expired");
        Assert.Equal(HttpStatusCode.OK, (await ActAsync(id, "release")).StatusCode); // decision 4a
        Assert.Equal((10m, 0m), await BalanceAsync(product, warehouse));
    }

    [Fact]
    public async Task InvalidReservations_AreRefused()
    {
        var (product, warehouse) = await SetUpAsync(onHand: 10);

        await AssertProblemAsync(await ReserveAsync(product, warehouse, 1, expiresAtUtc: DateTimeOffset.UtcNow.AddMinutes(-1)),
            HttpStatusCode.BadRequest, "reservation.expiry_invalid");
        await AssertProblemAsync(await ReserveAsync(product, warehouse, 1, expiresAtUtc: DateTimeOffset.UtcNow.AddDays(91)),
            HttpStatusCode.BadRequest, "reservation.expiry_invalid");
        await AssertProblemAsync(await ReserveAsync(product, warehouse, 1.5m), HttpStatusCode.BadRequest, "stock.quantity_invalid");
        await AssertProblemAsync(await ReserveAsync(product, Guid.NewGuid(), 1), HttpStatusCode.NotFound, "warehouse.not_found");
        await AssertProblemAsync(await ActAsync(Guid.NewGuid(), "release"), HttpStatusCode.NotFound, "reservation.not_found");
        Assert.Equal((10m, 0m), await BalanceAsync(product, warehouse));
    }

    [Fact]
    public async Task ARetriedReservation_WithTheSameKey_HoldsOnce()
    {
        var (product, warehouse) = await SetUpAsync(onHand: 10);
        var key = Guid.NewGuid().ToString();

        var first = await ReserveAsync(product, warehouse, 3, key: key);
        var retry = await ReserveAsync(product, warehouse, 3, key: key);

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (first.StatusCode, retry.StatusCode));
        Assert.True(retry.Headers.Contains(IdempotencyKey.ReplayedHeaderName));
        Assert.Single((await ListAsync($"productId={product}")).Items);
        Assert.Equal((10m, 3m), await BalanceAsync(product, warehouse));
    }

    [Fact]
    public async Task OperatorsAndAdmins_Reserve_AndReadReservations()
    {
        var (product, warehouse) = await SetUpAsync(onHand: 1);

        Assert.Equal(HttpStatusCode.Forbidden, (await ReserveAsync(product, warehouse, 1, client: _requester)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await ReserveAsync(product, warehouse, 1, client: _admin)).StatusCode); // Admin: every permission (2026-11-15)
        Assert.Equal(HttpStatusCode.Forbidden, (await _requester.GetAsync("/api/inventory/reservations")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _admin.GetAsync("/api/inventory/reservations")).StatusCode);
    }

    [Fact]
    public async Task List_FiltersByStatus()
    {
        var (product, warehouse) = await SetUpAsync(onHand: 10);
        var released = await ReserveIdAsync(product, warehouse, 1);
        var active = await ReserveIdAsync(product, warehouse, 1);
        await ActAsync(released, "release");

        Assert.Equal([active], (await ListAsync($"productId={product}&status=Active")).Items.Select(r => r.Id));
        Assert.Equal([released], (await ListAsync($"productId={product}&status=Released")).Items.Select(r => r.Id));
        Assert.Equal(2, (await ListAsync($"productId={product}")).TotalCount);
    }

    // ---------- concurrency ----------

    [Fact]
    public async Task FiftyParallelReservations_AgainstTenAvailable_ExactlyTenHold()
    {
        var (product, warehouse) = await SetUpAsync(onHand: 10);

        var responses = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => ReserveAsync(product, warehouse, 1)));

        Assert.Equal(10, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(40, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal((10m, 10m), await BalanceAsync(product, warehouse));
    }

    [Fact]
    public async Task IssuesAndReservations_Racing_ForTheSameStock_NeverOversell()
    {
        var (product, warehouse) = await SetUpAsync(onHand: 10);

        var responses = await Task.WhenAll(Enumerable.Range(0, 40).Select(i =>
            i % 2 == 0 ? StockAsync("issues", product, warehouse, 1) : ReserveAsync(product, warehouse, 1)));

        Assert.Equal(10, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        var (onHand, reserved) = await BalanceAsync(product, warehouse);
        Assert.Equal(0m, onHand - reserved); // everything is either gone or held, never more
    }

    [Fact]
    public async Task ReleaseAndConsume_AtTheSameMoment_ExactlyOneWins()
    {
        var (product, warehouse) = await SetUpAsync(onHand: 100);
        var ids = new List<Guid>();
        for (var i = 0; i < 10; i++)
            ids.Add(await ReserveIdAsync(product, warehouse, 1));

        var outcomes = await Task.WhenAll(ids.Select(async id =>
        {
            var both = await Task.WhenAll(ActAsync(id, "release"), ActAsync(id, "consume"));
            return both.Select(r => r.StatusCode).ToList();
        }));

        Assert.All(outcomes, pair => Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], pair.Order()));
        var consumed = outcomes.Count(pair => pair[1] == HttpStatusCode.OK);
        Assert.Equal((100m - consumed, 0m), await BalanceAsync(product, warehouse)); // each reservation ended exactly once
    }

    // ---------- helpers ----------

    private Task<HttpResponseMessage> ReserveAsync(Guid product, Guid warehouse, decimal quantity, string? reference = null,
        DateTimeOffset? expiresAtUtc = null, string? key = null, HttpClient? client = null) =>
        (client ?? _operator).SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/inventory/reservations")
        {
            Content = JsonContent.Create(new { productId = product, warehouseId = warehouse, quantity, reference, expiresAtUtc }),
            Headers = { { IdempotencyKey.HeaderName, key ?? Guid.NewGuid().ToString() } },
        });

    private async Task<Guid> ReserveIdAsync(Guid product, Guid warehouse, decimal quantity, DateTimeOffset? expiresAtUtc = null)
    {
        var response = await ReserveAsync(product, warehouse, quantity, expiresAtUtc: expiresAtUtc);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<StockReservationDto>(Json))!.Id;
    }

    private Task<HttpResponseMessage> ActAsync(Guid id, string action) =>
        _operator.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/reservations/{id}/{action}")
        {
            Headers = { { IdempotencyKey.HeaderName, Guid.NewGuid().ToString() } },
        });

    private Task<HttpResponseMessage> StockAsync(string command, Guid product, Guid warehouse, decimal quantity) =>
        _operator.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/{command}")
        {
            Content = JsonContent.Create(new { productId = product, warehouseId = warehouse, quantity }),
            Headers = { { IdempotencyKey.HeaderName, Guid.NewGuid().ToString() } },
        });

    private async Task MakeOverdueAsync(Guid id)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StockPilotDbContext>();
        Assert.Equal(1, await db.StockReservations.Where(r => r.Id == id)
            .ExecuteUpdateAsync(x => x.SetProperty(r => r.ExpiresAtUtc, DateTimeOffset.UtcNow.AddSeconds(-1))));
    }

    private async Task<(Guid Product, Guid Warehouse)> SetUpAsync(decimal onHand)
    {
        var token = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var product = await _operator.PostAsJsonAsync("/api/products",
            new { sku = $"RSV-{token}", name = $"Item {token}", categoryId = 1, unitOfMeasureId = Each, reorderThreshold = 0 });
        var warehouse = await _operator.PostAsJsonAsync("/api/warehouses", new { code = $"R-{token}", name = "Reservation warehouse" });
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (product.StatusCode, warehouse.StatusCode));
        var ids = ((await product.Content.ReadFromJsonAsync<ProductDto>(Json))!.Id, (await warehouse.Content.ReadFromJsonAsync<WarehouseDto>(Json))!.Id);
        Assert.Equal(HttpStatusCode.Created, (await StockAsync("receipts", ids.Item1, ids.Item2, onHand)).StatusCode);
        return ids;
    }

    private async Task<(decimal OnHand, decimal Reserved)> BalanceAsync(Guid product, Guid warehouse)
    {
        var balance = Assert.Single((await _operator.GetFromJsonAsync<PagedResult<InventoryBalanceDto>>(
            $"/api/inventory/balances?productId={product}&warehouseId={warehouse}", Json))!.Items);
        return (balance.QuantityOnHand, balance.QuantityReserved);
    }

    private async Task<PagedResult<StockReservationDto>> ListAsync(string query) =>
        (await _operator.GetFromJsonAsync<PagedResult<StockReservationDto>>($"/api/inventory/reservations?{query}", Json))!;

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }
}
