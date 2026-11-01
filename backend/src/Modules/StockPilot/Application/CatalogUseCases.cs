using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.StockPilot.Domain;

namespace ForgeSuite.Modules.StockPilot.Application;

public sealed record CreateProductCommand(
    string Sku, string Name, string? Description, int CategoryId, int UnitOfMeasureId, decimal ReorderThreshold);

/// <summary>SKU and unit are fixed after creation (P2-1 decision 1a), so they aren't here.</summary>
public sealed record UpdateProductCommand(string Name, string? Description, int CategoryId, decimal ReorderThreshold);

public sealed class CreateProduct(ICatalogStore store, TimeProvider clock)
{
    public async Task<Product> HandleAsync(CreateProductCommand command, CancellationToken cancellationToken)
    {
        var category = await RequireCategoryAsync(store, command.CategoryId, cancellationToken);
        var unit = await store.FindUnitAsync(command.UnitOfMeasureId, cancellationToken)
            ?? throw new DomainValidationException("product.unit_unknown", $"Unit of measure {command.UnitOfMeasureId} doesn't exist.");
        var product = new Product(command.Sku, command.Name, command.Description, category, unit, command.ReorderThreshold, clock);

        // A friendly answer for the common case; the unique index still catches two creates racing (→ conflict.duplicate).
        if (await store.SkuExistsAsync(product.Sku, cancellationToken))
            throw new DomainRuleViolationException("product.sku_taken", $"A product with SKU '{product.Sku}' already exists.");

        store.Add(product);
        await store.SaveChangesAsync(cancellationToken);
        return product;
    }

    internal static async Task<ProductCategory> RequireCategoryAsync(ICatalogStore store, int id, CancellationToken cancellationToken) =>
        await store.FindCategoryAsync(id, cancellationToken)
        ?? throw new DomainValidationException("product.category_unknown", $"Product category {id} doesn't exist.");
}

public sealed class UpdateProduct(ICatalogStore store, TimeProvider clock)
{
    public async Task<Product> HandleAsync(Guid id, UpdateProductCommand command, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        var product = await RequireProductAsync(store, id, cancellationToken);
        store.EnsureVersion(product, ifMatch);
        var category = await CreateProduct.RequireCategoryAsync(store, command.CategoryId, cancellationToken);
        var unit = (await store.FindUnitAsync(product.UnitOfMeasureId, cancellationToken))!;

        product.Update(command.Name, command.Description, category, unit, command.ReorderThreshold, clock);
        await store.SaveChangesAsync(cancellationToken);
        return product;
    }

    internal static async Task<Product> RequireProductAsync(ICatalogStore store, Guid id, CancellationToken cancellationToken) =>
        await store.FindProductAsync(id, cancellationToken)
        ?? throw new DomainNotFoundException("product.not_found", $"Product {id} doesn't exist.");
}

public sealed class ChangeProductActive(ICatalogStore store, TimeProvider clock)
{
    public async Task<Product> HandleAsync(Guid id, bool active, IfMatch? ifMatch, CancellationToken cancellationToken)
    {
        var product = await UpdateProduct.RequireProductAsync(store, id, cancellationToken);
        store.EnsureVersion(product, ifMatch);
        if (active)
            product.Reactivate(clock);
        else
            product.Deactivate(clock);

        await store.SaveChangesAsync(cancellationToken);
        return product;
    }
}

public sealed record CreateWarehouseCommand(string Code, string Name, string? Location);

public sealed record UpdateWarehouseCommand(string Name, string? Location);

public sealed class CreateWarehouse(ICatalogStore store, TimeProvider clock)
{
    public async Task<Warehouse> HandleAsync(CreateWarehouseCommand command, CancellationToken cancellationToken)
    {
        var warehouse = new Warehouse(command.Code, command.Name, command.Location, clock);
        if (await store.WarehouseCodeExistsAsync(warehouse.Code, cancellationToken))
            throw new DomainRuleViolationException("warehouse.code_taken", $"A warehouse with code '{warehouse.Code}' already exists.");

        store.Add(warehouse);
        await store.SaveChangesAsync(cancellationToken);
        return warehouse;
    }
}

public sealed class UpdateWarehouse(ICatalogStore store, TimeProvider clock)
{
    public async Task<Warehouse> HandleAsync(Guid id, UpdateWarehouseCommand command, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        var warehouse = await RequireWarehouseAsync(store, id, cancellationToken);
        store.EnsureVersion(warehouse, ifMatch);
        warehouse.Update(command.Name, command.Location, clock);
        await store.SaveChangesAsync(cancellationToken);
        return warehouse;
    }

    internal static async Task<Warehouse> RequireWarehouseAsync(ICatalogStore store, Guid id, CancellationToken cancellationToken) =>
        await store.FindWarehouseAsync(id, cancellationToken)
        ?? throw new DomainNotFoundException("warehouse.not_found", $"Warehouse {id} doesn't exist.");
}

public sealed class ChangeWarehouseActive(ICatalogStore store, IStockLedger ledger, TimeProvider clock)
{
    public async Task<Warehouse> HandleAsync(Guid id, bool active, IfMatch? ifMatch, CancellationToken cancellationToken)
    {
        var warehouse = await UpdateWarehouse.RequireWarehouseAsync(store, id, cancellationToken);
        store.EnsureVersion(warehouse, ifMatch);
        if (active)
            warehouse.Reactivate(clock);
        else
            warehouse.Deactivate(await ledger.HoldsStockAsync(warehouse.Id, cancellationToken), clock);

        await store.SaveChangesAsync(cancellationToken);
        return warehouse;
    }
}
