using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.StockPilot.Application;
using ForgeSuite.Modules.StockPilot.Domain;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;

internal sealed class CatalogStore(StockPilotDbContext db) : ICatalogStore
{
    public Task<Product?> FindProductAsync(Guid id, CancellationToken cancellationToken) =>
        db.Products.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<bool> SkuExistsAsync(string sku, CancellationToken cancellationToken) =>
        db.Products.AnyAsync(x => x.Sku == sku, cancellationToken);

    public Task<Warehouse?> FindWarehouseAsync(Guid id, CancellationToken cancellationToken) =>
        db.Warehouses.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<bool> WarehouseCodeExistsAsync(string code, CancellationToken cancellationToken) =>
        db.Warehouses.AnyAsync(x => x.Code == code, cancellationToken);

    public Task<ProductCategory?> FindCategoryAsync(int id, CancellationToken cancellationToken) =>
        db.ProductCategories.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<UnitOfMeasure?> FindUnitAsync(int id, CancellationToken cancellationToken) =>
        db.UnitsOfMeasure.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<AdjustmentReason?> FindAdjustmentReasonAsync(int id, CancellationToken cancellationToken) =>
        db.AdjustmentReasons.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public void EnsureVersion(Product product, IfMatch? ifMatch) => db.EnsureMatches(product, ifMatch, $"product '{product.Sku}'");

    public void EnsureVersion(Warehouse warehouse, IfMatch? ifMatch) => db.EnsureMatches(warehouse, ifMatch, $"warehouse '{warehouse.Code}'");

    public void Add(Product product) => db.Products.Add(product);

    public void Add(Warehouse warehouse) => db.Warehouses.Add(warehouse);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
