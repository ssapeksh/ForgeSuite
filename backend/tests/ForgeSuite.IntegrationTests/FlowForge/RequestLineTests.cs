using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.FlowForge.Api.Contracts;
using ForgeSuite.Modules.FlowForge.Domain;
using ForgeSuite.Modules.StockPilot.Api.Contracts;

namespace ForgeSuite.IntegrationTests.FlowForge;

/// <summary>
/// Phase 5 · P5-1 (ADR-008): a stock request lists what it needs; FlowForge checks each line against StockPilot's
/// catalog through the cross-module contract, when the draft is saved (400) and again at submit (409).
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class RequestLineTests(ForgeSuiteApiFactory factory)
{
    private const int Each = 1;
    private const int Kilogram = 3;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _operator = factory.CreateClientAs("lines-operator", Roles.Requester, Roles.InventoryOperator);

    private static string Token() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    private static object Line(Guid productId, Guid warehouseId, decimal quantity) => new { productId, warehouseId, quantity };

    private static object StockRequest(params object[] lines) =>
        new { title = "Parts for line 3", description = "Bolts and cable for the repair.", requestTypeCode = "STOCK", lines };

    [Fact]
    public async Task AStockRequest_KeepsItsLines_AndShowsThemAsTheCatalogDescribesThem()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        org.ClientFor(await org.PersonAsync("bob", org.TeamLead));
        var bolts = await ProductAsync(Each);
        var flour = await ProductAsync(Kilogram);
        var pune = await WarehouseAsync();

        var draft = await CreatedAsync(alice.PostAsJsonAsync("/api/requests", StockRequest(Line(bolts.Id, pune.Id, 100), Line(flour.Id, pune.Id, 2.5m))));
        Assert.Equal("STOCK", draft.RequestTypeCode);

        var lines = await LinesAsync(alice, draft.Id);
        Assert.Equal(
            [(1, bolts.Sku, bolts.Name, "EA", pune.Code, 100m), (2, flour.Sku, flour.Name, "KG", pune.Code, 2.5m)],
            lines.Select(l => (l.LineNumber, l.Sku, l.ProductName, l.UnitCode, l.WarehouseCode, l.Quantity)));
        Assert.All(lines, l => Assert.Equal((true, true, (Guid?)null), (l.ProductIsActive, l.WarehouseIsActive, l.ReservationId)));

        var submitted = await OkAsync(alice.PostAsync($"/api/requests/{draft.Id}/submit", null));
        Assert.Equal(RequestStatus.PendingApproval, submitted.Status);

        // Same visibility as the request (ADR-013): a stranger gets the same 404 as for a request that doesn't exist.
        var stranger = factory.CreateClientAs($"stranger-{Token()}", Roles.Requester);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/requests/{draft.Id}/lines")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await alice.GetAsync($"/api/requests/{Guid.NewGuid()}/lines")).StatusCode);
    }

    [Fact]
    public async Task OtherRequestTypes_HaveNoLines()
    {
        var requester = factory.CreateClientAs($"plain-{Token()}", Roles.Requester);
        var draft = await CreatedAsync(requester.PostAsJsonAsync("/api/requests", new { title = "Chairs", description = "Two ergonomic chairs" }));

        Assert.Empty(await LinesAsync(requester, draft.Id));
    }

    [Fact]
    public async Task InputMistakes_Are400_WithACode_AndNothingIsSaved()
    {
        var requester = factory.CreateClientAs($"mistakes-{Token()}", Roles.Requester);
        var bolts = await ProductAsync(Each);
        var flour = await ProductAsync(Kilogram);
        var pune = await WarehouseAsync();

        await AssertProblemAsync(requester.PostAsJsonAsync("/api/requests",
            new { title = "Chairs", description = "Two chairs", requestTypeCode = "PURCHASE", lines = new[] { Line(bolts.Id, pune.Id, 1) } }),
            HttpStatusCode.BadRequest, "request.lines_not_allowed");
        await AssertProblemAsync(requester.PostAsJsonAsync("/api/requests", StockRequest(Line(bolts.Id, pune.Id, 1), Line(bolts.Id, pune.Id, 2))),
            HttpStatusCode.BadRequest, "request.duplicate_line");
        await AssertProblemAsync(requester.PostAsJsonAsync("/api/requests",
            StockRequest([.. Enumerable.Range(1, RequestLine.MaxLinesPerRequest + 1).Select(_ => Line(Guid.NewGuid(), pune.Id, 1))])),
            HttpStatusCode.BadRequest, "request.too_many_lines");
        await AssertProblemAsync(requester.PostAsJsonAsync("/api/requests", StockRequest(Line(Guid.NewGuid(), pune.Id, 1))),
            HttpStatusCode.BadRequest, "request.line_product_unknown");
        await AssertProblemAsync(requester.PostAsJsonAsync("/api/requests", StockRequest(Line(bolts.Id, Guid.NewGuid(), 1))),
            HttpStatusCode.BadRequest, "request.line_warehouse_unknown");
        // Bolts are counted in whole units; flour may have decimals.
        await AssertProblemAsync(requester.PostAsJsonAsync("/api/requests", StockRequest(Line(flour.Id, pune.Id, 2.5m), Line(bolts.Id, pune.Id, 2.5m))),
            HttpStatusCode.BadRequest, "request.line_quantity_invalid", detailContains: $"Line 2: {bolts.Sku} is counted in whole EA");
        await AssertProblemAsync(requester.PostAsJsonAsync("/api/requests", StockRequest(Line(flour.Id, pune.Id, 1.2345m))),
            HttpStatusCode.BadRequest, "request.line_quantity_invalid");

        // Missing or non-positive values are caught by the DTO's validation, field by field.
        var missing = await requester.PostAsJsonAsync("/api/requests", StockRequest(new { warehouseId = pune.Id, quantity = 0 }));
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        var errors = (await missing.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.Contains(errors.EnumerateObject(), e => e.Name.Contains("ProductId", StringComparison.Ordinal));
        Assert.Contains(errors.EnumerateObject(), e => e.Name.Contains("Quantity", StringComparison.Ordinal));

        var mine = await requester.GetFromJsonAsync<ForgeSuite.BuildingBlocks.Pagination.PagedResult<RequestResponseDto>>("/api/requests?createdByMe=true", Json);
        Assert.Equal(0, mine!.TotalCount);
    }

    [Fact]
    public async Task EditingADraft_ReplacesItsLines_ChangingTheTypeClearsThem()
    {
        var requester = factory.CreateClientAs($"editor-{Token()}", Roles.Requester);
        var bolts = await ProductAsync(Each);
        var cable = await ProductAsync(Each);
        var pune = await WarehouseAsync();
        var mumbai = await WarehouseAsync();
        var draft = await CreatedAsync(requester.PostAsJsonAsync("/api/requests", StockRequest(Line(bolts.Id, pune.Id, 100), Line(cable.Id, pune.Id, 5))));

        // The same pair can come back in the new list: the old rows are deleted before the new ones are inserted.
        var edited = await OkAsync(requester.SendAsync(Put(draft.Id, draft.ETag, StockRequest(Line(cable.Id, mumbai.Id, 7), Line(bolts.Id, pune.Id, 80)))));
        Assert.Equal([(1, cable.Id, mumbai.Id, 7m), (2, bolts.Id, pune.Id, 80m)],
            (await LinesAsync(requester, draft.Id)).Select(l => (l.LineNumber, l.ProductId, l.WarehouseId, l.Quantity)));
        Assert.NotEqual(draft.ETag, edited.ETag); // the lines are part of the request's version

        await OkAsync(requester.SendAsync(Put(draft.Id, edited.ETag, new { title = "Parts for line 3", description = "Not stock after all.", requestTypeCode = "GENERAL" })));
        Assert.Empty(await LinesAsync(requester, draft.Id));
    }

    [Fact]
    public async Task AStockRequestWithoutLines_IsADraft_ButCantBeSubmitted()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        org.ClientFor(await org.PersonAsync("bob", org.TeamLead));
        var bolts = await ProductAsync(Each);
        var pune = await WarehouseAsync();

        var draft = await CreatedAsync(alice.PostAsJsonAsync("/api/requests", StockRequest()));
        await AssertProblemAsync(alice.PostAsync($"/api/requests/{draft.Id}/submit", null), HttpStatusCode.Conflict, "request.lines_required");

        var withLines = await OkAsync(alice.SendAsync(Put(draft.Id, draft.ETag, StockRequest(Line(bolts.Id, pune.Id, 3)))));
        Assert.Equal(RequestStatus.PendingApproval, (await OkAsync(alice.PostAsync($"/api/requests/{withLines.Id}/submit", null))).Status);
    }

    [Fact]
    public async Task ADiscontinuedProduct_OrAClosedWarehouse_Is400WhenSaving_And409AtSubmit()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        org.ClientFor(await org.PersonAsync("bob", org.TeamLead));
        var bolts = await ProductAsync(Each);
        var cable = await ProductAsync(Each);
        var pune = await WarehouseAsync();
        var closing = await WarehouseAsync();

        // Discontinued before the draft: the input is wrong.
        await DeactivateAsync($"/api/products/{cable.Id}");
        await AssertProblemAsync(alice.PostAsJsonAsync("/api/requests", StockRequest(Line(bolts.Id, pune.Id, 1), Line(cable.Id, pune.Id, 1))),
            HttpStatusCode.BadRequest, "request.line_unavailable", detailContains: $"Line 2: product {cable.Sku} is discontinued");

        // Closed after the draft was saved: the draft is fine, but it can't go to approval like this.
        var draft = await CreatedAsync(alice.PostAsJsonAsync("/api/requests", StockRequest(Line(bolts.Id, pune.Id, 1), Line(bolts.Id, closing.Id, 1))));
        await DeactivateAsync($"/api/warehouses/{closing.Id}");
        await AssertProblemAsync(alice.PostAsync($"/api/requests/{draft.Id}/submit", null),
            HttpStatusCode.Conflict, "request.line_unavailable", detailContains: $"warehouse {closing.Code} is closed");

        var line = (await LinesAsync(alice, draft.Id))[1];
        Assert.Equal((closing.Code, false), (line.WarehouseCode, line.WarehouseIsActive)); // the lines endpoint shows why
    }

    private async Task<ProductDto> ProductAsync(int unitId)
    {
        var sku = $"LN-{Token()}";
        var response = await _operator.PostAsJsonAsync("/api/products",
            new { sku, name = $"Item {sku}", categoryId = 1, unitOfMeasureId = unitId, reorderThreshold = 0 });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ProductDto>(Json))!;
    }

    private async Task<WarehouseDto> WarehouseAsync()
    {
        var response = await _operator.PostAsJsonAsync("/api/warehouses", new { code = $"W-{Token()}", name = "Test warehouse" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<WarehouseDto>(Json))!;
    }

    private async Task DeactivateAsync(string path) =>
        Assert.Equal(HttpStatusCode.OK, (await _operator.PostAsync($"{path}/deactivate", null)).StatusCode);

    private static async Task<IReadOnlyList<RequestLineDto>> LinesAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<List<RequestLineDto>>($"/api/requests/{id}/lines", Json))!;

    private static HttpRequestMessage Put(Guid id, string etag, object body)
    {
        var message = new HttpRequestMessage(HttpMethod.Put, $"/api/requests/{id}") { Content = JsonContent.Create(body) };
        message.Headers.TryAddWithoutValidation("If-Match", etag);
        return message;
    }

    private static async Task<RequestResponseDto> CreatedAsync(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<RequestResponseDto>(Json))!;
    }

    private static async Task<RequestResponseDto> OkAsync(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<RequestResponseDto>(Json))!;
    }

    private static async Task AssertProblemAsync(Task<HttpResponseMessage> call, HttpStatusCode status, string code, string? detailContains = null)
    {
        var response = await call;
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"expected {(int)status}, got {(int)response.StatusCode}: {body}");
        using var json = JsonDocument.Parse(body);
        Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
        if (detailContains is not null)
            Assert.Contains(detailContains, json.RootElement.GetProperty("detail").GetString());
    }
}
