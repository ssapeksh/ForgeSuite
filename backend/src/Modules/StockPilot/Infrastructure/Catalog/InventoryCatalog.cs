using ForgeSuite.Contracts.Inventory;
using ForgeSuite.Modules.StockPilot.Domain;
using ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.StockPilot.Infrastructure.Catalog;

/// <summary>
/// StockPilot's side of the cross-module catalog contract (ADR-008): FlowForge checks request lines through it.
/// Read-only, no tracking, one query per call.
/// </summary>
internal sealed class InventoryCatalog(StockPilotDbContext db) : IInventoryCatalog
{
    public async Task<IReadOnlyList<CatalogProduct>> GetProductsAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default)
    {
        if (productIds.Count == 0)
            return [];

        var ids = productIds.Distinct().ToList();
        return await db.Products.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .Join(db.UnitsOfMeasure, p => p.UnitOfMeasureId, u => u.Id, (p, u) =>
                new CatalogProduct(p.Id, p.Sku, p.Name, u.Code, u.AllowsFractions ? Product.QuantityScale : 0, p.IsActive))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<CatalogWarehouse>> GetWarehousesAsync(IReadOnlyCollection<Guid> warehouseIds, CancellationToken cancellationToken = default)
    {
        if (warehouseIds.Count == 0)
            return [];

        var ids = warehouseIds.Distinct().ToList();
        return await db.Warehouses.AsNoTracking()
            .Where(w => ids.Contains(w.Id))
            .Select(w => new CatalogWarehouse(w.Id, w.Code, w.Name, w.IsActive))
            .ToListAsync(cancellationToken);
    }
}
