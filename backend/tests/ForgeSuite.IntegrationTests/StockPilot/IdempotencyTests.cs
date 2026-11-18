using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Idempotency;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.Modules.StockPilot.Api.Contracts;
using ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ForgeSuite.IntegrationTests.StockPilot;

/// <summary>
/// Phase 2 · P2-3: Idempotency-Key on stock commands (ADR-005). A retried command is applied once and answered the same;
/// a key reused for something else is refused; failures aren't remembered.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class IdempotencyTests(ForgeSuiteApiFactory factory)
{
    private const int Each = 1;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _operator = factory.CreateClientAs("idem-operator", Roles.Requester, Roles.InventoryOperator);
    private readonly HttpClient _otherOperator = factory.CreateClientAs("idem-operator-2", Roles.Requester, Roles.InventoryOperator);

    private static string NewKey() => Guid.NewGuid().ToString();

    [Fact]
    public async Task Retry_WithTheSameKey_ReplaysTheFirstResponse_AndMovesStockOnce()
    {
        var (product, warehouse) = await StockLocationAsync();
        var key = NewKey();

        var first = await PostAsync(_operator, "receipts", Movement(product, warehouse, 5), key);
        var retry = await PostAsync(_operator, "receipts", Movement(product, warehouse, 5), key);

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (first.StatusCode, retry.StatusCode));
        Assert.False(first.Headers.Contains(IdempotencyKey.ReplayedHeaderName));
        Assert.Equal("true", Assert.Single(retry.Headers.GetValues(IdempotencyKey.ReplayedHeaderName)));
        Assert.Equal(first.Headers.Location, retry.Headers.Location);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await retry.Content.ReadAsStringAsync());
        Assert.Equal("application/json", retry.Content.Headers.ContentType?.MediaType);
        Assert.Single(await HistoryAsync(product));
        Assert.Equal(5m, await OnHandAsync(product));
    }

    [Fact]
    public async Task AnOrdinaryRetry_IsAnsweredWithoutAFailedInsert_SoNothingIsLoggedAsAnError()
    {
        // ISSUE-101: the replay used to come from a failed insert, which EF Core logs at Error before the filter
        // handles it. A retry after the first attempt finished must leave no Error in the log.
        var logs = new CapturingLoggerProvider();
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureLogging(logging => logging.AddProvider(logs)));
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            factory.Tokens.Create("idem-operator", Roles.Requester, Roles.InventoryOperator));
        var (product, warehouse) = await StockLocationAsync();
        var key = NewKey();

        var first = await PostAsync(client, "receipts", Movement(product, warehouse, 3), key);
        var retry = await PostAsync(client, "receipts", Movement(product, warehouse, 3), key);
        var reused = await PostAsync(client, "receipts", Movement(product, warehouse, 4), key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal("true", Assert.Single(retry.Headers.GetValues(IdempotencyKey.ReplayedHeaderName)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, reused.StatusCode);
        Assert.Equal(3m, await OnHandAsync(product));
        Assert.NotEmpty(logs.Lines); // the capture works
        Assert.DoesNotContain(logs.Lines, line => line.StartsWith("Error ", StringComparison.Ordinal) || line.StartsWith("Critical ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheSameRequest_WrittenDifferently_IsStillTheSameRequest()
    {
        var (product, warehouse) = await StockLocationAsync();
        var key = NewKey();

        // Whitespace and property order differ; the bound request is identical.
        var first = await PostRawAsync("receipts", $$"""{"productId":"{{product}}","warehouseId":"{{warehouse}}","quantity":2}""", key);
        var retry = await PostRawAsync("receipts", $$"""{ "quantity": 2,  "warehouseId": "{{warehouse}}", "productId": "{{product}}" }""", key);

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (first.StatusCode, retry.StatusCode));
        Assert.True(retry.Headers.Contains(IdempotencyKey.ReplayedHeaderName));
        Assert.Equal(2m, await OnHandAsync(product));
    }

    [Fact]
    public async Task TheSameKey_ForADifferentRequest_Is422_AndChangesNothing()
    {
        var (product, warehouse) = await StockLocationAsync();
        var key = NewKey();
        await PostAsync(_operator, "receipts", Movement(product, warehouse, 5), key);

        var differentQuantity = await PostAsync(_operator, "receipts", Movement(product, warehouse, 6), key);

        await AssertProblemAsync(differentQuantity, HttpStatusCode.UnprocessableEntity, "idempotency.key_reused");
        Assert.Equal(5m, await OnHandAsync(product));
    }

    [Fact]
    public async Task AKey_BelongsToOneOperation_AndOneUser()
    {
        var (product, warehouse) = await StockLocationAsync();
        var key = NewKey();

        var receipt = await PostAsync(_operator, "receipts", Movement(product, warehouse, 5), key);
        var issue = await PostAsync(_operator, "issues", Movement(product, warehouse, 1), key); // another operation
        var colleague = await PostAsync(_otherOperator, "receipts", Movement(product, warehouse, 5), key); // another user

        Assert.All([receipt, issue, colleague], r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        Assert.All([receipt, issue, colleague], r => Assert.False(r.Headers.Contains(IdempotencyKey.ReplayedHeaderName)));
        Assert.Equal(9m, await OnHandAsync(product)); // 5 - 1 + 5
    }

    [Theory]
    [InlineData(null, "idempotency.key_required")]
    [InlineData("   ", "idempotency.key_required")]
    [InlineData("has space", "idempotency.key_invalid")]
    public async Task AMissingOrMalformedKey_Is400_AndNothingMoves(string? key, string code)
    {
        var (product, warehouse) = await StockLocationAsync();

        await AssertProblemAsync(await PostAsync(_operator, "receipts", Movement(product, warehouse, 1), key), HttpStatusCode.BadRequest, code);
        Assert.Empty(await HistoryAsync(product));
    }

    [Fact]
    public async Task AKeyLongerThan100Characters_Is400()
    {
        var (product, warehouse) = await StockLocationAsync();

        Assert.Equal(HttpStatusCode.Created, (await PostAsync(_operator, "receipts", Movement(product, warehouse, 1), new string('k', 100))).StatusCode);
        await AssertProblemAsync(await PostAsync(_operator, "receipts", Movement(product, warehouse, 1), new string('k', 101)),
            HttpStatusCode.BadRequest, "idempotency.key_invalid");
    }

    [Fact]
    public async Task AFailedCommand_IsNotRemembered_SoTheRetryRunsAgain()
    {
        var (product, warehouse) = await StockLocationAsync();
        var key = NewKey();

        var tooEarly = await PostAsync(_operator, "issues", Movement(product, warehouse, 3), key); // nothing in stock yet
        await PostAsync(_operator, "receipts", Movement(product, warehouse, 5), NewKey());
        var retry = await PostAsync(_operator, "issues", Movement(product, warehouse, 3), key);

        await AssertProblemAsync(tooEarly, HttpStatusCode.Conflict, "stock.insufficient");
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.False(retry.Headers.Contains(IdempotencyKey.ReplayedHeaderName));
        Assert.Equal(2m, await OnHandAsync(product));
    }

    [Fact]
    public async Task AnExpiredKey_RunsAsANewRequest()
    {
        var (product, warehouse) = await StockLocationAsync();
        var key = NewKey();
        await PostAsync(_operator, "receipts", Movement(product, warehouse, 4), key);

        // 24 hours later (ADR-005 retention), as far as the record is concerned.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StockPilotDbContext>();
            Assert.Equal(1, await db.Set<IdempotencyRecord>().Where(x => x.Key == key)
                .ExecuteUpdateAsync(x => x.SetProperty(r => r.ExpiresAtUtc, DateTimeOffset.UtcNow.AddSeconds(-1))));
        }

        var later = await PostAsync(_operator, "receipts", Movement(product, warehouse, 4), key);

        Assert.Equal(HttpStatusCode.Created, later.StatusCode);
        Assert.False(later.Headers.Contains(IdempotencyKey.ReplayedHeaderName));
        Assert.Equal(8m, await OnHandAsync(product));
    }

    // ---------- the double-submit race ----------

    [Fact]
    public async Task TwentyParallelCopies_OfOneRequest_MoveStockOnce_AndAllGetTheSameAnswer()
    {
        for (var round = 0; round < 3; round++)
        {
            var (product, warehouse) = await StockLocationAsync();
            var key = NewKey();

            var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => PostAsync(_operator, "receipts", Movement(product, warehouse, 1), key)));

            Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
            Assert.Equal(19, responses.Count(r => r.Headers.Contains(IdempotencyKey.ReplayedHeaderName)));
            var ids = await Task.WhenAll(responses.Select(async r => (await r.Content.ReadFromJsonAsync<StockMovementDto>(Json))!.Id));
            Assert.Single(ids.Distinct());
            Assert.Single(await HistoryAsync(product));
            Assert.Equal(1m, await OnHandAsync(product));
        }
    }

    // ---------- helpers ----------

    private static object Movement(Guid product, Guid warehouse, decimal quantity) => new { productId = product, warehouseId = warehouse, quantity };

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string command, object body, string? key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/{command}") { Content = JsonContent.Create(body) };
        if (key is not null)
            request.Headers.TryAddWithoutValidation(IdempotencyKey.HeaderName, key);
        return client.SendAsync(request);
    }

    private Task<HttpResponseMessage> PostRawAsync(string command, string json, string key) =>
        _operator.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/{command}")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
            Headers = { { IdempotencyKey.HeaderName, key } },
        });

    private async Task<(Guid Product, Guid Warehouse)> StockLocationAsync()
    {
        var token = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var product = await _operator.PostAsJsonAsync("/api/products",
            new { sku = $"IDEM-{token}", name = $"Item {token}", categoryId = 1, unitOfMeasureId = Each, reorderThreshold = 0 });
        var warehouse = await _operator.PostAsJsonAsync("/api/warehouses", new { code = $"W-{token}", name = "Idempotency warehouse" });
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (product.StatusCode, warehouse.StatusCode));
        return ((await product.Content.ReadFromJsonAsync<ProductDto>(Json))!.Id, (await warehouse.Content.ReadFromJsonAsync<WarehouseDto>(Json))!.Id);
    }

    private async Task<decimal> OnHandAsync(Guid product) =>
        (await _operator.GetFromJsonAsync<PagedResult<InventoryBalanceDto>>($"/api/inventory/balances?productId={product}", Json))!
        .Items.Sum(b => b.QuantityOnHand);

    private async Task<IReadOnlyList<StockMovementDto>> HistoryAsync(Guid product) =>
        (await _operator.GetFromJsonAsync<PagedResult<StockMovementDto>>($"/api/inventory/movements?productId={product}&pageSize=100", Json))!.Items;

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }
}
