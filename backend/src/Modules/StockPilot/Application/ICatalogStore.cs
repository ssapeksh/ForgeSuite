using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.Modules.StockPilot.Domain;

namespace ForgeSuite.Modules.StockPilot.Application;

/// <summary>Persistence port for the catalog use cases. Implemented in Infrastructure with EF Core.</summary>
public interface ICatalogStore
{
    Task<Product?> FindProductAsync(Guid id, CancellationToken cancellationToken);
    Task<bool> SkuExistsAsync(string sku, CancellationToken cancellationToken);
    Task<Warehouse?> FindWarehouseAsync(Guid id, CancellationToken cancellationToken);
    Task<bool> WarehouseCodeExistsAsync(string code, CancellationToken cancellationToken);
    Task<ProductCategory?> FindCategoryAsync(int id, CancellationToken cancellationToken);
    Task<UnitOfMeasure?> FindUnitAsync(int id, CancellationToken cancellationToken);
    Task<AdjustmentReason?> FindAdjustmentReasonAsync(int id, CancellationToken cancellationToken);

    /// <summary>412 concurrency.stale when <paramref name="ifMatch"/> is given and doesn't match (ADR-004).</summary>
    void EnsureVersion(Product product, IfMatch? ifMatch);

    void EnsureVersion(Warehouse warehouse, IfMatch? ifMatch);

    void Add(Product product);
    void Add(Warehouse warehouse);
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
