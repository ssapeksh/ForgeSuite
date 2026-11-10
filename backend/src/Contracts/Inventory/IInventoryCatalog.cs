namespace ForgeSuite.Contracts.Inventory;

/// <summary>
/// StockPilot's catalog as other modules may read it (ADR-008): what a FlowForge request line points at. Read-only;
/// ids that don't exist are simply missing from the answer.
/// </summary>
public interface IInventoryCatalog
{
    Task<IReadOnlyList<CatalogProduct>> GetProductsAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CatalogWarehouse>> GetWarehousesAsync(IReadOnlyCollection<Guid> warehouseIds, CancellationToken cancellationToken = default);
}

/// <summary>
/// A product and how it may be counted: <paramref name="MaxDecimals"/> is 0 for whole-number units (EA, BOX) and 3 for
/// the others (KG, L), the same rule StockPilot applies to every stock movement.
/// </summary>
public sealed record CatalogProduct(Guid ProductId, string Sku, string Name, string UnitCode, int MaxDecimals, bool IsActive);

public sealed record CatalogWarehouse(Guid WarehouseId, string Code, string Name, bool IsActive);
