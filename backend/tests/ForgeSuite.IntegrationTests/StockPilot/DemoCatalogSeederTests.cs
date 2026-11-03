using System.Net.Http.Json;
using System.Text.Json;
using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.Modules.StockPilot;
using ForgeSuite.Modules.StockPilot.Api.Contracts;

namespace ForgeSuite.IntegrationTests.StockPilot;

/// <summary>The Development demo catalog (Seed:DemoCatalog): runs against the migrated schema and is safe to repeat.</summary>
[Collection(ApiCollection.Name)]
public sealed class DemoCatalogSeederTests(ForgeSuiteApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Seeding_Twice_CreatesTheDemoCatalogOnce()
    {
        await factory.Services.SeedDemoCatalogAsync();
        await factory.Services.SeedDemoCatalogAsync();

        var reader = factory.CreateClientAs("demo-catalog-reader", Roles.Requester);
        var paper = await reader.GetFromJsonAsync<PagedResult<ProductDto>>("/api/products?search=PPR-A4", Json);
        var warehouses = await reader.GetFromJsonAsync<List<WarehouseDto>>("/api/warehouses", Json);

        var product = Assert.Single(paper!.Items);
        Assert.Equal(("BOX", "Consumables", 10m), (product.UnitOfMeasureCode, product.CategoryName, product.ReorderThreshold));
        Assert.Equal((AuditActor.System, AuditActor.System), (product.CreatedBy, product.UpdatedBy)); // nobody signed in
        Assert.Single(warehouses!, w => w.Code == "WH-PUN");
        Assert.Single(warehouses!, w => w.Code == "WH-MUM");
    }
}
