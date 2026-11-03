using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.Modules.Core.Api.Contracts;
using ForgeSuite.Modules.StockPilot.Api.Contracts;

namespace ForgeSuite.IntegrationTests.StockPilot;

/// <summary>Phase 2 · P2-1: products, warehouses and reference data (stockpilot schema).</summary>
[Collection(ApiCollection.Name)]
public sealed class CatalogTests(ForgeSuiteApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _operator = factory.CreateClientAs("catalog-operator", Roles.Requester, Roles.InventoryOperator);
    private readonly HttpClient _requester = factory.CreateClientAs("catalog-requester", Roles.Requester);

    // The database is shared by every test in the collection: SKUs, codes and search words are made unique.
    private static string Token() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    private static object NewProduct(string sku, string name = "Laptop", decimal threshold = 5, int categoryId = 1, int unitId = 1) =>
        new { sku, name, description = (string?)null, categoryId, unitOfMeasureId = unitId, reorderThreshold = threshold };

    [Fact]
    public async Task ReferenceLists_ComeFromTheMigration()
    {
        var units = (await _requester.GetFromJsonAsync<List<UnitOfMeasureDto>>("/api/units-of-measure", Json))!;
        var categories = await _requester.GetFromJsonAsync<List<ReferenceItemDto>>("/api/product-categories", Json);
        var reasons = await _requester.GetFromJsonAsync<List<ReferenceItemDto>>("/api/adjustment-reasons", Json);

        Assert.Equal(["EA", "BOX", "KG", "L"], units.Select(u => u.Code));
        Assert.False(units.Single(u => u.Code == "EA").AllowsFractions);
        Assert.True(units.Single(u => u.Code == "KG").AllowsFractions);
        Assert.Equal(["Consumables", "Electronics", "Furniture"], categories!.Select(c => c.Name));
        Assert.Equal(["DAMAGED", "LOST", "FOUND", "COUNT_CORRECTION"], reasons!.Select(r => r.Code));
    }

    [Fact]
    public async Task Create_AsInventoryOperator_NormalisesTheSku_AndReturnsTheETag()
    {
        var sku = $"lap-{Token()}";

        var response = await _operator.PostAsJsonAsync("/api/products", NewProduct(sku));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var product = (await response.Content.ReadFromJsonAsync<ProductDto>(Json))!;
        Assert.Equal(sku.ToUpperInvariant(), product.Sku);
        Assert.Equal("Electronics", product.CategoryName);
        Assert.Equal("EA", product.UnitOfMeasureCode);
        Assert.Equal(product.ETag, response.Headers.ETag?.Tag);
        Assert.Equal(response.Headers.Location!.AbsolutePath, $"/api/products/{product.Id}");
    }

    [Fact]
    public async Task Requester_CanRead_ButNotChange()
    {
        var product = await CreateAsync($"RD-{Token()}");

        Assert.Equal(HttpStatusCode.OK, (await _requester.GetAsync($"/api/products/{product.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _requester.PostAsJsonAsync("/api/products", NewProduct($"NO-{Token()}"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _requester.PostAsync($"/api/products/{product.Id}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await _requester.PostAsJsonAsync("/api/warehouses", new { code = $"WH-{Token()[..6]}", name = "Nope" })).StatusCode);
    }

    [Fact]
    public async Task Admin_CanMaintainTheCatalogToo()
    {
        var admin = factory.CreateClientAs("catalog-admin", Roles.Admin);

        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync("/api/products", NewProduct($"ADM-{Token()}"))).StatusCode);
    }

    [Fact]
    public async Task DuplicateSku_InAnySpelling_Is409()
    {
        var sku = $"DUP-{Token()}";
        await CreateAsync(sku);

        var response = await _operator.PostAsJsonAsync("/api/products", NewProduct($"  {sku.ToLowerInvariant()} "));

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "product.sku_taken");
    }

    [Fact]
    public async Task TwoCreatesWithTheSameSku_AtTheSameMoment_TheUniqueIndexLetsOnlyOneIn()
    {
        var sku = $"RACE-{Token()}";

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => _operator.PostAsJsonAsync("/api/products", NewProduct(sku))));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
    }

    [Theory]
    [InlineData(99, 1, "product.category_unknown")]
    [InlineData(1, 99, "product.unit_unknown")]
    public async Task UnknownCategoryOrUnit_Is400(int categoryId, int unitId, string code) =>
        await AssertProblemAsync(
            await _operator.PostAsJsonAsync("/api/products", NewProduct($"UNK-{Token()}", categoryId: categoryId, unitId: unitId)),
            HttpStatusCode.BadRequest, code);

    [Fact]
    public async Task FractionalThreshold_ForAWholeNumberUnit_Is400() =>
        await AssertProblemAsync(
            await _operator.PostAsJsonAsync("/api/products", NewProduct($"FRA-{Token()}", threshold: 2.5m)),
            HttpStatusCode.BadRequest, "product.threshold_invalid");

    [Fact]
    public async Task Update_NeedsIfMatch_RefusesAStaleOne_AndChangesTheETag()
    {
        var product = await CreateAsync($"UPD-{Token()}");
        var edit = new { name = "Laptop, 16 GB", description = "For developers", categoryId = 1, reorderThreshold = 8 };

        Assert.Equal((HttpStatusCode)428, (await PutAsync($"/api/products/{product.Id}", edit, ifMatch: null)).StatusCode);

        var saved = await PutAsync($"/api/products/{product.Id}", edit, product.ETag);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var updated = (await saved.Content.ReadFromJsonAsync<ProductDto>(Json))!;
        Assert.Equal(("Laptop, 16 GB", 8m), (updated.Name, updated.ReorderThreshold));
        Assert.NotEqual(product.ETag, updated.ETag);

        await AssertProblemAsync(await PutAsync($"/api/products/{product.Id}", edit, product.ETag), HttpStatusCode.PreconditionFailed, "concurrency.stale");
    }

    [Fact]
    public async Task Deactivated_IsHiddenFromTheList_UnlessAskedFor_AndCanComeBack()
    {
        var word = Token();
        var product = await CreateAsync($"DEA-{word}", name: $"Chair {word}");

        Assert.Equal(HttpStatusCode.OK, (await _operator.PostAsync($"/api/products/{product.Id}/deactivate", null)).StatusCode);
        Assert.Empty((await SearchAsync(word)).Items);
        Assert.Single((await SearchAsync(word, "&includeInactive=true")).Items);

        Assert.Equal(HttpStatusCode.OK, (await _operator.PostAsync($"/api/products/{product.Id}/reactivate", null)).StatusCode);
        Assert.Single((await SearchAsync(word)).Items);
    }

    [Fact]
    public async Task Search_MatchesSkuOrName_AnywhereAndInAnyCase_PagedAndOrderedBySku()
    {
        var word = Token();
        await CreateAsync($"C-{word}", name: "Desk");
        await CreateAsync($"A-{Token()}", name: $"Monitor {word.ToLowerInvariant()}");
        await CreateAsync($"B-{word}", name: "Lamp");

        var first = await SearchAsync(word, "&pageSize=2");
        var second = await SearchAsync(word, "&pageSize=2&page=2");

        Assert.Equal(3, first.TotalCount);
        Assert.Equal(2, first.TotalPages);
        Assert.StartsWith("A-", first.Items[0].Sku);
        Assert.StartsWith("B-", first.Items[1].Sku);
        Assert.StartsWith("C-", Assert.Single(second.Items).Sku);
    }

    [Fact]
    public async Task Search_TreatsLikeWildcardsAsPlainText()
    {
        var word = Token();
        await CreateAsync($"PCT-{word}", name: $"Cotton 100% {word}");
        await CreateAsync($"UND-{word}", name: $"Cotton 100 {word}");
        await CreateAsync($"BRK-{word}", name: $"Box [x] {word}");
        await CreateAsync($"BRX-{word}", name: $"Box x {word}");

        // "%", "_" and "[…]" are LIKE wildcards: unescaped, "100%" would match both, "_" everything, "[x]" plain "x".
        var percent = await SearchAsync(Uri.EscapeDataString($"100% {word}"));
        var underscore = await SearchAsync(Uri.EscapeDataString($"_ {word}"));
        var bracket = await SearchAsync(Uri.EscapeDataString($"[x] {word}")); // unescaped, "[x]" is a set matching "x"

        Assert.Equal($"PCT-{word}", Assert.Single(percent.Items).Sku);
        Assert.Empty(underscore.Items);
        Assert.Equal($"BRK-{word}", Assert.Single(bracket.Items).Sku);
    }

    [Fact]
    public async Task Paging_OutOfRange_Is400() =>
        Assert.Equal(HttpStatusCode.BadRequest, (await _requester.GetAsync("/api/products?pageSize=500")).StatusCode);

    [Fact]
    public async Task Warehouses_CreateNormalise_RefuseDuplicates_AndListByCode()
    {
        var code = $"wh-{Token()[..8]}";
        var created = await _operator.PostAsJsonAsync("/api/warehouses", new { code, name = "Pune", location = "Hinjewadi" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var warehouse = (await created.Content.ReadFromJsonAsync<WarehouseDto>(Json))!;
        Assert.Equal(code.ToUpperInvariant(), warehouse.Code);

        await AssertProblemAsync(await _operator.PostAsJsonAsync("/api/warehouses", new { code, name = "Again" }),
            HttpStatusCode.Conflict, "warehouse.code_taken");

        var list = await _requester.GetFromJsonAsync<List<WarehouseDto>>("/api/warehouses", Json);
        Assert.Contains(list!, w => w.Id == warehouse.Id);
        Assert.Equal(list!.Select(w => w.Code).Order(StringComparer.Ordinal), list!.Select(w => w.Code));
    }

    [Fact]
    public async Task Warehouse_Update_NeedsIfMatch_AndDeactivationHidesIt()
    {
        var created = await _operator.PostAsJsonAsync("/api/warehouses", new { code = $"WH-{Token()[..8]}", name = "Mumbai" });
        var warehouse = (await created.Content.ReadFromJsonAsync<WarehouseDto>(Json))!;

        Assert.Equal((HttpStatusCode)428, (await PutAsync($"/api/warehouses/{warehouse.Id}", new { name = "Mumbai East" }, null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PutAsync($"/api/warehouses/{warehouse.Id}", new { name = "Mumbai East" }, warehouse.ETag)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _operator.PostAsync($"/api/warehouses/{warehouse.Id}/deactivate", null)).StatusCode);

        Assert.DoesNotContain((await _requester.GetFromJsonAsync<List<WarehouseDto>>("/api/warehouses", Json))!, w => w.Id == warehouse.Id);
        Assert.Contains((await _requester.GetFromJsonAsync<List<WarehouseDto>>("/api/warehouses?includeInactive=true", Json))!, w => w.Id == warehouse.Id);
    }

    [Fact]
    public async Task UnknownIds_Are404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _requester.GetAsync($"/api/products/{Guid.NewGuid()}")).StatusCode);
        await AssertProblemAsync(await _operator.PostAsync($"/api/warehouses/{Guid.NewGuid()}/deactivate", null),
            HttpStatusCode.NotFound, "warehouse.not_found");
    }

    // ---------- Gate 2: every catalog change records who made it ----------

    [Fact]
    public async Task Audit_RecordsWhoCreated_AndWhoChangedLast()
    {
        var admin = factory.CreateClientAs("catalog-auditor", Roles.Admin);
        var (operatorId, adminId) = (await MeAsync(_operator), await MeAsync(admin));

        var product = await CreateAsync($"AUD-{Token()}");
        Assert.Equal((operatorId, operatorId), (product.CreatedBy, product.UpdatedBy));

        var edit = new HttpRequestMessage(HttpMethod.Put, $"/api/products/{product.Id}")
        {
            Content = JsonContent.Create(new { name = "Audited laptop", description = (string?)null, categoryId = 1, reorderThreshold = 5 }),
        };
        edit.Headers.TryAddWithoutValidation("If-Match", product.ETag);
        var edited = (await (await admin.SendAsync(edit)).Content.ReadFromJsonAsync<ProductDto>(Json))!;
        Assert.Equal((operatorId, adminId), (edited.CreatedBy, edited.UpdatedBy));

        var created = await _operator.PostAsJsonAsync("/api/warehouses", new { code = $"WA-{Token()[..8]}", name = "Audited" });
        var warehouse = (await created.Content.ReadFromJsonAsync<WarehouseDto>(Json))!;
        var deactivated = (await (await admin.PostAsync($"/api/warehouses/{warehouse.Id}/deactivate", null))
            .Content.ReadFromJsonAsync<WarehouseDto>(Json))!;
        Assert.Equal((operatorId, operatorId), (warehouse.CreatedBy, warehouse.UpdatedBy));
        Assert.Equal((operatorId, adminId), (deactivated.CreatedBy, deactivated.UpdatedBy));
    }

    // ---------- helpers ----------

    /// <summary>The caller's AppUser id (only the id: MeDto's enums need converters these options don't have).</summary>
    private static async Task<Guid> MeAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/users/me", Json)).GetProperty(nameof(MeDto.Id).ToLowerInvariant()).GetGuid();

    private async Task<ProductDto> CreateAsync(string sku, string name = "Laptop")
    {
        var response = await _operator.PostAsJsonAsync("/api/products", NewProduct(sku, name));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ProductDto>(Json))!;
    }

    private async Task<PagedResult<ProductDto>> SearchAsync(string search, string extra = "") =>
        (await _requester.GetFromJsonAsync<PagedResult<ProductDto>>($"/api/products?search={search}{extra}", Json))!;

    private Task<HttpResponseMessage> PutAsync(string url, object body, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, url) { Content = JsonContent.Create(body) };
        if (ifMatch is not null)
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        return _operator.SendAsync(request);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }
}
