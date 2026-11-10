using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Contracts.Inventory;
using ForgeSuite.Modules.FlowForge.Domain;

namespace ForgeSuite.Modules.FlowForge.Application;

/// <summary>
/// Checks request lines against StockPilot's catalog through the cross-module contract (ADR-008): the product and the
/// warehouse exist and are active, and the quantity suits the product's unit. When a draft is saved, a problem is the
/// input's (400); at submit, the catalog may have changed since (409).
/// </summary>
public sealed class RequestLineCatalog(IInventoryCatalog catalog)
{
    /// <summary>When a draft is created or edited: the lines' own rules first, then the catalog. Every problem is a 400.</summary>
    public async Task EnsureValidAsync(RequestDetails details, CancellationToken cancellationToken)
    {
        var lines = details.Lines ?? [];
        RequestLine.Validate(lines, details.RequiresStock);
        await CheckAsync(lines, atSubmit: false, cancellationToken);
    }

    /// <summary>At submit: a product or warehouse deactivated since the draft was saved is a 409.</summary>
    public Task EnsureStillAvailableAsync(IReadOnlyList<RequestLine> lines, CancellationToken cancellationToken) =>
        CheckAsync(lines.OrderBy(l => l.LineNumber).Select(l => new RequestLineInput(l.ProductId, l.WarehouseId, l.Quantity)).ToList(),
            atSubmit: true, cancellationToken);

    private async Task CheckAsync(IReadOnlyList<RequestLineInput> lines, bool atSubmit, CancellationToken cancellationToken)
    {
        if (lines.Count == 0)
            return;

        var products = (await catalog.GetProductsAsync(lines.Select(l => l.ProductId).ToList(), cancellationToken))
            .ToDictionary(p => p.ProductId);
        var warehouses = (await catalog.GetWarehousesAsync(lines.Select(l => l.WarehouseId).ToList(), cancellationToken))
            .ToDictionary(w => w.WarehouseId);

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var number = i + 1;
            if (!products.TryGetValue(line.ProductId, out var product))
                throw new DomainValidationException("request.line_product_unknown", $"Line {number}: product {line.ProductId} doesn't exist.");
            if (!warehouses.TryGetValue(line.WarehouseId, out var warehouse))
                throw new DomainValidationException("request.line_warehouse_unknown", $"Line {number}: warehouse {line.WarehouseId} doesn't exist.");

            if (!product.IsActive || !warehouse.IsActive)
            {
                var what = !product.IsActive ? $"product {product.Sku} is discontinued" : $"warehouse {warehouse.Code} is closed";
                var message = $"Line {number}: {what}.";
                throw atSubmit
                    ? new DomainRuleViolationException("request.line_unavailable", message + " Edit the request before submitting it.")
                    : new DomainValidationException("request.line_unavailable", message);
            }

            if (decimal.Round(line.Quantity, product.MaxDecimals) != line.Quantity)
                throw new DomainValidationException("request.line_quantity_invalid", product.MaxDecimals == 0
                    ? $"Line {number}: {product.Sku} is counted in whole {product.UnitCode}."
                    : $"Line {number}: at most {product.MaxDecimals} decimal places for {product.Sku}.");
        }
    }
}
