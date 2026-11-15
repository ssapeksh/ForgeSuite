using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Idempotency;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.Modules.StockPilot.Api.Contracts;
using ForgeSuite.Modules.StockPilot.Domain;

namespace ForgeSuite.IntegrationTests.StockPilot;

/// <summary>Phase 2 · P2-4: transfers are all or nothing, preserve the total, and can't oversell or deadlock.</summary>
[Collection(ApiCollection.Name)]
public sealed class StockTransferTests(ForgeSuiteApiFactory factory)
{
    private const int Each = 1;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _operator = factory.CreateClientAs("transfer-operator", Roles.Requester, Roles.InventoryOperator);
    private readonly HttpClient _requester = factory.CreateClientAs("transfer-requester", Roles.Requester);
    private readonly HttpClient _admin = factory.CreateClientAs("transfer-admin", Roles.Admin);

    [Fact]
    public async Task Transfer_MovesStock_KeepsTheTotal_AndWritesTwoLinkedLines()
    {
        var (product, pune, mumbai) = await SetUpAsync();
        await ReceiveAsync(product, pune, 10);

        var response = await TransferAsync(product, pune, mumbai, 4, reference: "TR-1001");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var transfer = (await response.Content.ReadFromJsonAsync<StockTransferDto>(Json))!;
        Assert.Equal($"/api/inventory/transfers/{transfer.Id}", response.Headers.Location!.AbsolutePath);
        Assert.Equal((4m, "TR-1001"), (transfer.Quantity, transfer.Reference));
        Assert.Equal((MovementType.TransferOut, pune, 6m, transfer.Id), (transfer.Out.Type, transfer.Out.WarehouseId, transfer.Out.OnHandAfter, transfer.Out.TransferId));
        Assert.Equal((MovementType.TransferIn, mumbai, 4m, transfer.Id), (transfer.In.Type, transfer.In.WarehouseId, transfer.In.OnHandAfter, transfer.In.TransferId));
        Assert.Equal((6m, 4m), (await OnHandAsync(product, pune), await OnHandAsync(product, mumbai)));
        Assert.Equal(transfer, await _operator.GetFromJsonAsync<StockTransferDto>($"/api/inventory/transfers/{transfer.Id}", Json));
    }

    [Fact]
    public async Task NotEnoughAtTheSource_Is409_AndLeavesNoTraceAnywhere()
    {
        var (product, pune, mumbai) = await SetUpAsync();
        await ReceiveAsync(product, pune, 3);

        var response = await TransferAsync(product, pune, mumbai, 4);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "stock.insufficient");
        Assert.Equal((3m, 0m), (await OnHandAsync(product, pune), await OnHandAsync(product, mumbai)));
        Assert.Empty(await BalancesAsync(product, mumbai));        // not even an empty balance row was left behind
        Assert.Empty((await ListAsync($"productId={product}")).Items);
        Assert.Single(await HistoryAsync(product));                // just the receipt
    }

    [Fact]
    public async Task TheDestinationFirstInLockOrder_StillRollsBack_WhenTheSourceFallsShort()
    {
        // Whichever warehouse sorts first is changed first (ADR-015 amendment). Try both directions, so one of them
        // increases the destination BEFORE finding the source short, and must roll that increase back.
        var (product, a, b) = await SetUpAsync();
        await ReceiveAsync(product, a, 1);
        await ReceiveAsync(product, b, 1);

        await AssertProblemAsync(await TransferAsync(product, a, b, 2), HttpStatusCode.Conflict, "stock.insufficient");
        await AssertProblemAsync(await TransferAsync(product, b, a, 2), HttpStatusCode.Conflict, "stock.insufficient");

        Assert.Equal((1m, 1m), (await OnHandAsync(product, a), await OnHandAsync(product, b)));
        Assert.Equal(2, (await HistoryAsync(product)).Count);
    }

    [Fact]
    public async Task InvalidTransfers_AreRefused()
    {
        var (product, pune, mumbai) = await SetUpAsync();
        await ReceiveAsync(product, pune, 5);
        var closed = await CreateWarehouseAsync();
        Assert.Equal(HttpStatusCode.OK, (await _operator.PostAsync($"/api/warehouses/{closed}/deactivate", null)).StatusCode);

        await AssertProblemAsync(await TransferAsync(product, pune, pune, 1), HttpStatusCode.BadRequest, "transfer.same_warehouse");
        await AssertProblemAsync(await TransferAsync(product, pune, Guid.NewGuid(), 1), HttpStatusCode.NotFound, "warehouse.not_found");
        await AssertProblemAsync(await TransferAsync(Guid.NewGuid(), pune, mumbai, 1), HttpStatusCode.NotFound, "product.not_found");
        await AssertProblemAsync(await TransferAsync(product, pune, closed, 1), HttpStatusCode.Conflict, "warehouse.inactive");
        await AssertProblemAsync(await TransferAsync(product, pune, mumbai, 1.5m), HttpStatusCode.BadRequest, "stock.quantity_invalid");
        Assert.Equal(5m, await OnHandAsync(product, pune));
    }

    [Fact]
    public async Task ADiscontinuedProduct_CanStillBeRelocated()
    {
        var (product, pune, mumbai) = await SetUpAsync();
        await ReceiveAsync(product, pune, 2);
        Assert.Equal(HttpStatusCode.OK, (await _operator.PostAsync($"/api/products/{product}/deactivate", null)).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await TransferAsync(product, pune, mumbai, 2)).StatusCode);
        Assert.Equal(2m, await OnHandAsync(product, mumbai));
    }

    [Fact]
    public async Task ARetriedTransfer_WithTheSameKey_HappensOnce()
    {
        var (product, pune, mumbai) = await SetUpAsync();
        await ReceiveAsync(product, pune, 5);
        var key = Guid.NewGuid().ToString();

        var first = await TransferAsync(product, pune, mumbai, 2, key: key);
        var retry = await TransferAsync(product, pune, mumbai, 2, key: key);

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (first.StatusCode, retry.StatusCode));
        Assert.True(retry.Headers.Contains(IdempotencyKey.ReplayedHeaderName));
        Assert.Equal(first.Headers.Location, retry.Headers.Location);
        Assert.Single((await ListAsync($"productId={product}")).Items);
        Assert.Equal((3m, 2m), (await OnHandAsync(product, pune), await OnHandAsync(product, mumbai)));
    }

    [Fact]
    public async Task OperatorsAndAdmins_Transfer_AndReadTransfers()
    {
        var (product, pune, mumbai) = await SetUpAsync();
        await ReceiveAsync(product, pune, 1);

        Assert.Equal(HttpStatusCode.Forbidden, (await TransferAsync(product, pune, mumbai, 1, client: _requester)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await TransferAsync(product, pune, mumbai, 1, client: _admin)).StatusCode); // Admin: every permission (2026-11-15)
        Assert.Equal(HttpStatusCode.Forbidden, (await _requester.GetAsync("/api/inventory/transfers")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _admin.GetAsync("/api/inventory/transfers")).StatusCode);
    }

    [Fact]
    public async Task List_IsNewestFirst_AndAWarehouseMatchesEitherSide()
    {
        var (product, pune, mumbai) = await SetUpAsync();
        var delhi = await CreateWarehouseAsync();
        await ReceiveAsync(product, pune, 10);
        await TransferAsync(product, pune, mumbai, 1);
        await TransferAsync(product, mumbai, delhi, 1);
        await TransferAsync(product, pune, delhi, 1);

        var forMumbai = await ListAsync($"warehouseId={mumbai}");
        var forProduct = await ListAsync($"productId={product}");

        Assert.Equal(2, forMumbai.TotalCount); // in from Pune, out to Delhi
        Assert.Equal([delhi, delhi, mumbai], forProduct.Items.Select(t => t.ToWarehouseId));
        Assert.Equal(HttpStatusCode.BadRequest, (await _operator.GetAsync("/api/inventory/transfers?pageSize=0")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _operator.GetAsync($"/api/inventory/transfers/{Guid.NewGuid()}")).StatusCode);
    }

    // ---------- concurrency ----------

    [Fact]
    public async Task FiftyParallelTransfers_AgainstTenAvailable_ExactlyTenHappen_AndNothingIsLost()
    {
        for (var round = 0; round < 3; round++)
        {
            var (product, pune, mumbai) = await SetUpAsync();
            await ReceiveAsync(product, pune, 10);

            var responses = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => TransferAsync(product, pune, mumbai, 1)));

            Assert.Equal(10, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
            Assert.Equal(40, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
            Assert.Equal((0m, 10m), (await OnHandAsync(product, pune), await OnHandAsync(product, mumbai)));
            Assert.Equal(10, (await ListAsync($"productId={product}&pageSize=100")).TotalCount);
            Assert.Equal(21, (await HistoryAsync(product)).Count); // 1 receipt + 10 × (out + in)
        }
    }

    [Fact]
    public async Task OppositeTransfers_AtTheSameTime_DontDeadlock_AndTheTotalStays()
    {
        for (var round = 0; round < 3; round++)
        {
            var (product, a, b) = await SetUpAsync();
            await ReceiveAsync(product, a, 50);
            await ReceiveAsync(product, b, 50);

            var responses = await Task.WhenAll(Enumerable.Range(0, 40).Select(i =>
                i % 2 == 0 ? TransferAsync(product, a, b, 1) : TransferAsync(product, b, a, 1)));

            // A deadlock victim would surface as a 500 (SQL Server error 1205).
            Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
            Assert.Equal((50m, 50m), (await OnHandAsync(product, a), await OnHandAsync(product, b)));
        }
    }

    // ---------- helpers ----------

    private Task<HttpResponseMessage> TransferAsync(Guid product, Guid from, Guid to, decimal quantity, string? reference = null,
        string? key = null, HttpClient? client = null) =>
        (client ?? _operator).SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/inventory/transfers")
        {
            Content = JsonContent.Create(new { productId = product, fromWarehouseId = from, toWarehouseId = to, quantity, reference }),
            Headers = { { IdempotencyKey.HeaderName, key ?? Guid.NewGuid().ToString() } },
        });

    private async Task ReceiveAsync(Guid product, Guid warehouse, decimal quantity)
    {
        var response = await _operator.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/inventory/receipts")
        {
            Content = JsonContent.Create(new { productId = product, warehouseId = warehouse, quantity }),
            Headers = { { IdempotencyKey.HeaderName, Guid.NewGuid().ToString() } },
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private async Task<(Guid Product, Guid A, Guid B)> SetUpAsync()
    {
        var token = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var product = await _operator.PostAsJsonAsync("/api/products",
            new { sku = $"TRF-{token}", name = $"Item {token}", categoryId = 1, unitOfMeasureId = Each, reorderThreshold = 0 });
        Assert.Equal(HttpStatusCode.Created, product.StatusCode);
        return ((await product.Content.ReadFromJsonAsync<ProductDto>(Json))!.Id, await CreateWarehouseAsync(), await CreateWarehouseAsync());
    }

    private async Task<Guid> CreateWarehouseAsync()
    {
        var response = await _operator.PostAsJsonAsync("/api/warehouses", new { code = $"T-{Guid.NewGuid().ToString("N")[..10]}", name = "Transfer warehouse" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<WarehouseDto>(Json))!.Id;
    }

    private async Task<IReadOnlyList<InventoryBalanceDto>> BalancesAsync(Guid product, Guid warehouse) =>
        (await _operator.GetFromJsonAsync<PagedResult<InventoryBalanceDto>>($"/api/inventory/balances?productId={product}&warehouseId={warehouse}", Json))!.Items;

    private async Task<decimal> OnHandAsync(Guid product, Guid warehouse) => (await BalancesAsync(product, warehouse)).Sum(b => b.QuantityOnHand);

    private async Task<PagedResult<StockTransferDto>> ListAsync(string query) =>
        (await _operator.GetFromJsonAsync<PagedResult<StockTransferDto>>($"/api/inventory/transfers?{query}", Json))!;

    private async Task<IReadOnlyList<StockMovementDto>> HistoryAsync(Guid product) =>
        (await _operator.GetFromJsonAsync<PagedResult<StockMovementDto>>($"/api/inventory/movements?productId={product}&pageSize=100", Json))!.Items;

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }
}
