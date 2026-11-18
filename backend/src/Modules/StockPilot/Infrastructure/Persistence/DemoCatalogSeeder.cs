using ForgeSuite.Modules.StockPilot.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;

/// <summary>
/// Demo catalog for Development and the Demo stack (enabled by Seed:DemoCatalog=true). Idempotent: anything that already exists (by SKU or
/// warehouse code) is left alone. Uses the reference data the migration seeds.
/// </summary>
internal sealed class DemoCatalogSeeder(StockPilotDbContext db, TimeProvider clock, ILogger<DemoCatalogSeeder> logger)
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var categories = await db.ProductCategories.ToDictionaryAsync(x => x.Code, cancellationToken);
        var units = await db.UnitsOfMeasure.ToDictionaryAsync(x => x.Code, cancellationToken);

        await ProductAsync("LAP-001", "Laptop, 14 inch, 16 GB", categories["ELECTRONICS"], units["EA"], 5);
        await ProductAsync("MON-027", "Monitor, 27 inch", categories["ELECTRONICS"], units["EA"], 3);
        await ProductAsync("CHR-001", "Office chair", categories["FURNITURE"], units["EA"], 2);
        await ProductAsync("PPR-A4", "Paper, A4, box of 5 reams", categories["CONSUMABLES"], units["BOX"], 10);
        await ProductAsync("CLN-001", "Cleaning liquid", categories["CONSUMABLES"], units["L"], 7.5m);

        await WarehouseAsync("WH-PUN", "Pune", "Hinjewadi Phase 1");
        await WarehouseAsync("WH-MUM", "Mumbai", "Andheri East");

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Demo catalog is in place (5 products, warehouses WH-PUN and WH-MUM).");

        async Task ProductAsync(string sku, string name, ProductCategory category, UnitOfMeasure unit, decimal threshold)
        {
            if (!await db.Products.AnyAsync(x => x.Sku == sku, cancellationToken))
                db.Products.Add(new Product(sku, name, description: null, category, unit, threshold, clock));
        }

        async Task WarehouseAsync(string code, string name, string location)
        {
            if (!await db.Warehouses.AnyAsync(x => x.Code == code, cancellationToken))
                db.Warehouses.Add(new Warehouse(code, name, location, clock));
        }
    }
}
