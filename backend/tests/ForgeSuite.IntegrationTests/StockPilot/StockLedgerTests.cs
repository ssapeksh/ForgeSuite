using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.Modules.StockPilot.Api.Contracts;
using ForgeSuite.Modules.StockPilot.Domain;

namespace ForgeSuite.IntegrationTests.StockPilot;

/// <summary>Phase 2 · P2-2: the stock ledger (ADR-015), including Gate 2's "no oversell, every change recorded".</summary>
[Collection(ApiCollection.Name)]
public sealed class StockLedgerTests(ForgeSuiteApiFactory factory)
{
    private const int Each = 1;
    private const int Kilogram = 3;
    private const int Damaged = 1;
    private const int Found = 3;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _operator = factory.CreateClientAs("ledger-operator", Roles.Requester, Roles.InventoryOperator);
    private readonly HttpClient _requester = factory.CreateClientAs("ledger-requester", Roles.Requester);
    private readonly HttpClient _admin = factory.CreateClientAs("ledger-admin", Roles.Admin);

    private static string Token() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    [Fact]
    public async Task Receipt_CreatesTheBalance_AndALedgerLineWithTheBalanceAfter()
    {
        var (product, warehouse) = await StockLocationAsync();

        var response = await PostAsync("receipts", Movement(product, warehouse, 12, reference: "PO-1001"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var movement = (await response.Content.ReadFromJsonAsync<StockMovementDto>(Json))!;
        Assert.Equal((MovementType.Receipt, 12m, 12m, 0m, "PO-1001"), (movement.Type, movement.Quantity, movement.OnHandAfter, movement.ReservedAfter, movement.Reference));
        Assert.Equal($"/api/inventory/movements/{movement.Id}", response.Headers.Location!.AbsolutePath);
        var balance = Assert.Single((await BalancesAsync(product)).Items);
        Assert.Equal((12m, 0m, 12m), (balance.QuantityOnHand, balance.QuantityReserved, balance.QuantityAvailable));
    }

    [Fact]
    public async Task Issue_TakesOnlyWhatIsAvailable()
    {
        var (product, warehouse) = await StockLocationAsync();
        await ReceiveAsync(product, warehouse, 5);

        var tooMuch = await PostAsync("issues", Movement(product, warehouse, 6));
        var fine = await PostAsync("issues", Movement(product, warehouse, 5));
        var nothingLeft = await PostAsync("issues", Movement(product, warehouse, 1));

        await AssertProblemAsync(tooMuch, HttpStatusCode.Conflict, "stock.insufficient", "5 available, 6 requested");
        Assert.Equal(0m, (await fine.Content.ReadFromJsonAsync<StockMovementDto>(Json))!.OnHandAfter);
        await AssertProblemAsync(nothingLeft, HttpStatusCode.Conflict, "stock.insufficient", "0 available");
    }

    [Fact]
    public async Task Issue_WhereThereWasNeverStock_Is409NotAnError()
    {
        var (product, warehouse) = await StockLocationAsync();

        await AssertProblemAsync(await PostAsync("issues", Movement(product, warehouse, 1)), HttpStatusCode.Conflict, "stock.insufficient", "0 available");
    }

    [Fact]
    public async Task Adjustments_NeedADirectionAndAReason_AndOutIsLimitedLikeAnIssue()
    {
        var (product, warehouse) = await StockLocationAsync();
        await ReceiveAsync(product, warehouse, 3);

        var found = await PostAsync("adjustments", Adjustment(product, warehouse, "In", 2, Found));
        var damaged = await PostAsync("adjustments", Adjustment(product, warehouse, "Out", 1, Damaged));
        var tooMuch = await PostAsync("adjustments", Adjustment(product, warehouse, "Out", 9, Damaged));
        var noReason = await PostAsync("adjustments", new { productId = product, warehouseId = warehouse, direction = "Out", quantity = 1 });

        var foundMovement = (await found.Content.ReadFromJsonAsync<StockMovementDto>(Json))!;
        Assert.Equal((MovementType.AdjustmentIn, 5m, "FOUND"), (foundMovement.Type, foundMovement.OnHandAfter, foundMovement.AdjustmentReasonCode));
        var damagedMovement = (await damaged.Content.ReadFromJsonAsync<StockMovementDto>(Json))!;
        Assert.Equal((MovementType.AdjustmentOut, 4m, "DAMAGED"), (damagedMovement.Type, damagedMovement.OnHandAfter, damagedMovement.AdjustmentReasonCode));
        await AssertProblemAsync(tooMuch, HttpStatusCode.Conflict, "stock.insufficient");
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
    }

    [Fact]
    public async Task Quantities_FollowTheProductsUnit()
    {
        var (laptop, warehouse) = await StockLocationAsync();
        var (flour, _) = await StockLocationAsync(unitId: Kilogram, warehouse: warehouse);

        await AssertProblemAsync(await PostAsync("receipts", Movement(laptop, warehouse, 1.5m)), HttpStatusCode.BadRequest, "stock.quantity_invalid");
        Assert.Equal(HttpStatusCode.Created, (await PostAsync("receipts", Movement(flour, warehouse, 1.25m))).StatusCode);
        await AssertProblemAsync(await PostAsync("receipts", Movement(flour, warehouse, 1.0005m)), HttpStatusCode.BadRequest, "stock.quantity_invalid");
    }

    [Fact]
    public async Task OperatorsAndAdmins_MoveStock_EveryoneSeesBalances_HistoryIsForOperatorsAndAdmins()
    {
        var (product, warehouse) = await StockLocationAsync();
        await ReceiveAsync(product, warehouse, 1);

        Assert.Equal(HttpStatusCode.Forbidden, (await _requester.PostAsJsonAsync("/api/inventory/receipts", Movement(product, warehouse, 1))).StatusCode);
        // Admin holds every role's permissions (2026-11-15), here with no InventoryOperator role at all.
        Assert.Equal(HttpStatusCode.Created, (await PostAsync("issues", Movement(product, warehouse, 1), _admin)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _requester.GetAsync($"/api/inventory/balances?productId={product}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _requester.GetAsync($"/api/inventory/movements?productId={product}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _admin.GetAsync($"/api/inventory/movements?productId={product}")).StatusCode);
    }

    [Fact]
    public async Task DeactivatedProduct_CanStillLeave_ButNothingNewArrives()
    {
        var (product, warehouse) = await StockLocationAsync();
        await ReceiveAsync(product, warehouse, 2);
        Assert.Equal(HttpStatusCode.OK, (await _operator.PostAsync($"/api/products/{product}/deactivate", null)).StatusCode);

        await AssertProblemAsync(await PostAsync("receipts", Movement(product, warehouse, 1)), HttpStatusCode.Conflict, "product.inactive");
        Assert.Equal(HttpStatusCode.Created, (await PostAsync("issues", Movement(product, warehouse, 2))).StatusCode);
    }

    [Fact]
    public async Task Warehouse_HoldingStock_CantBeDeactivated_UntilItsEmpty_ThenNothingMoves()
    {
        var (product, warehouse) = await StockLocationAsync();
        await ReceiveAsync(product, warehouse, 1);

        await AssertProblemAsync(await _operator.PostAsync($"/api/warehouses/{warehouse}/deactivate", null), HttpStatusCode.Conflict, "warehouse.has_stock");

        Assert.Equal(HttpStatusCode.Created, (await PostAsync("issues", Movement(product, warehouse, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _operator.PostAsync($"/api/warehouses/{warehouse}/deactivate", null)).StatusCode);
        await AssertProblemAsync(await PostAsync("receipts", Movement(product, warehouse, 1)), HttpStatusCode.Conflict, "warehouse.inactive");
    }

    [Fact]
    public async Task LowStock_IsTotalAvailableAcrossWarehouses_AtOrBelowTheThreshold()
    {
        var word = Token();
        var pune = await CreateWarehouseAsync();
        var mumbai = await CreateWarehouseAsync();
        var low = await CreateProductAsync($"LOW-{word}", threshold: 10);
        var fine = await CreateProductAsync($"OK-{word}", threshold: 10);
        var none = await CreateProductAsync($"NONE-{word}", threshold: 0); // no stock anywhere: 0 <= 0, so listed
        await ReceiveAsync(low, pune, 6);
        await ReceiveAsync(low, mumbai, 4); // 10 in total: at the threshold counts as low
        await ReceiveAsync(fine, pune, 6);
        await ReceiveAsync(fine, mumbai, 5); // 11: fine

        var listed = (await _requester.GetFromJsonAsync<PagedResult<LowStockDto>>("/api/inventory/low-stock?pageSize=100", Json))!.Items;

        var lowRow = Assert.Single(listed, x => x.ProductId == low);
        Assert.Equal((10m, 10m, 10m), (lowRow.QuantityOnHand, lowRow.QuantityAvailable, lowRow.ReorderThreshold));
        Assert.Contains(listed, x => x.ProductId == none);
        Assert.DoesNotContain(listed, x => x.ProductId == fine);
    }

    [Fact]
    public async Task Movements_NewestFirst_AndFilterable()
    {
        var (product, warehouse) = await StockLocationAsync();
        await ReceiveAsync(product, warehouse, 3);
        await PostAsync("issues", Movement(product, warehouse, 1));

        var history = (await _operator.GetFromJsonAsync<PagedResult<StockMovementDto>>($"/api/inventory/movements?productId={product}", Json))!;

        Assert.Equal([MovementType.Issue, MovementType.Receipt], history.Items.Select(m => m.Type));
        var single = await _operator.GetFromJsonAsync<StockMovementDto>($"/api/inventory/movements/{history.Items[0].Id}", Json);
        Assert.Equal(2m, single!.OnHandAfter);
    }

    // ---------- Gate 2: no oversell, every change recorded ----------

    [Fact]
    public async Task FiftyParallelIssues_AgainstTenInStock_ExactlyTenSucceed_NeverNegative()
    {
        for (var round = 0; round < 3; round++)
        {
            var (product, warehouse) = await StockLocationAsync();
            await ReceiveAsync(product, warehouse, 10);

            var responses = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => PostAsync("issues", Movement(product, warehouse, 1))));

            Assert.Equal(10, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
            Assert.Equal(40, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
            Assert.Equal(0m, Assert.Single((await BalancesAsync(product)).Items).QuantityOnHand);

            // Each success saw a different "after": 9, 8, … 0. The guarded update applied them one at a time.
            var issues = (await HistoryAsync(product)).Where(m => m.Type == MovementType.Issue).ToList();
            Assert.Equal(10, issues.Count);
            Assert.Equal(Enumerable.Range(0, 10).Select(i => (decimal)i).Order(), issues.Select(m => m.OnHandAfter).Order());
        }
    }

    [Fact]
    public async Task ParallelFirstReceipts_MakeOneBalance_WithEveryUnitCounted()
    {
        var (product, warehouse) = await StockLocationAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => PostAsync("receipts", Movement(product, warehouse, 1))));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        Assert.Equal(20m, Assert.Single((await BalancesAsync(product)).Items).QuantityOnHand);
        Assert.Equal(Enumerable.Range(1, 20).Select(i => (decimal)i), (await HistoryAsync(product)).Select(m => m.OnHandAfter).Order());
    }

    [Fact]
    public async Task TheLedger_ReconcilesWithTheBalance()
    {
        var (product, warehouse) = await StockLocationAsync();
        await ReceiveAsync(product, warehouse, 10);
        await PostAsync("issues", Movement(product, warehouse, 3));
        await PostAsync("adjustments", Adjustment(product, warehouse, "In", 2, Found));
        await PostAsync("adjustments", Adjustment(product, warehouse, "Out", 4, Damaged));
        await PostAsync("issues", Movement(product, warehouse, 99)); // refused: leaves no trace

        var history = (await HistoryAsync(product)).OrderBy(m => m.Id).ToList();
        var running = 0m;
        foreach (var m in history)
        {
            running += m.Type is MovementType.Receipt or MovementType.AdjustmentIn ? m.Quantity : -m.Quantity;
            Assert.Equal(running, m.OnHandAfter); // every snapshot matches the replayed total
        }

        Assert.Equal(4, history.Count);
        Assert.Equal(running, Assert.Single((await BalancesAsync(product)).Items).QuantityOnHand); // 10 - 3 + 2 - 4 = 5
        Assert.Equal(5m, running);
    }

    // ---------- helpers ----------

    private static object Movement(Guid product, Guid warehouse, decimal quantity, string? reference = null) =>
        new { productId = product, warehouseId = warehouse, quantity, reference };

    private static object Adjustment(Guid product, Guid warehouse, string direction, decimal quantity, int reasonId) =>
        new { productId = product, warehouseId = warehouse, direction, quantity, reasonId };

    // Each call is a new action, so a new Idempotency-Key (ADR-005; IdempotencyTests covers retries).
    private Task<HttpResponseMessage> PostAsync(string command, object body, HttpClient? client = null) =>
        (client ?? _operator).SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/{command}")
    {
        Content = JsonContent.Create(body),
        Headers = { { "Idempotency-Key", Guid.NewGuid().ToString() } },
    });

    private async Task ReceiveAsync(Guid product, Guid warehouse, decimal quantity) =>
        Assert.Equal(HttpStatusCode.Created, (await PostAsync("receipts", Movement(product, warehouse, quantity))).StatusCode);

    private async Task<(Guid Product, Guid Warehouse)> StockLocationAsync(int unitId = Each, Guid? warehouse = null) =>
        (await CreateProductAsync($"STK-{Token()}", unitId: unitId), warehouse ?? await CreateWarehouseAsync());

    private async Task<Guid> CreateProductAsync(string sku, decimal threshold = 0, int unitId = Each)
    {
        var response = await _operator.PostAsJsonAsync("/api/products",
            new { sku, name = $"Item {sku}", categoryId = 1, unitOfMeasureId = unitId, reorderThreshold = threshold });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ProductDto>(Json))!.Id;
    }

    private async Task<Guid> CreateWarehouseAsync()
    {
        var response = await _operator.PostAsJsonAsync("/api/warehouses", new { code = $"W-{Token()}", name = "Test warehouse" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<WarehouseDto>(Json))!.Id;
    }

    private async Task<PagedResult<InventoryBalanceDto>> BalancesAsync(Guid product) =>
        (await _requester.GetFromJsonAsync<PagedResult<InventoryBalanceDto>>($"/api/inventory/balances?productId={product}", Json))!;

    private async Task<IReadOnlyList<StockMovementDto>> HistoryAsync(Guid product) =>
        (await _operator.GetFromJsonAsync<PagedResult<StockMovementDto>>($"/api/inventory/movements?productId={product}&pageSize=100", Json))!.Items;

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code, string? detailContains = null)
    {
        Assert.Equal(status, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
        if (detailContains is not null)
            Assert.Contains(detailContains, body.RootElement.GetProperty("detail").GetString());
    }
}
