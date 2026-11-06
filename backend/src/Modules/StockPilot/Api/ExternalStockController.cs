using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.StockPilot.Api.Contracts;
using ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.StockPilot.Api;

/// <summary>
/// Stock for external applications (ADR-018): API key with the stock.read scope, rate limited per client. StockPilot
/// owns it (decision 1a) because it owns the data and the shape; DevGate only decides who may call.
/// </summary>
[ApiController]
[ExternalApi]
[Route($"{ExternalApi.RoutePrefix}/stock")]
[RequireScope(ExternalScopes.StockRead)]
public sealed class ExternalStockController(StockPilotDbContext db) : ControllerBase
{
    /// <summary>
    /// Available stock by SKU, then warehouse code; active products in active warehouses only. Filter by
    /// <paramref name="sku"/> and/or <paramref name="warehouse"/> (codes, any case).
    /// </summary>
    [HttpGet("balances")]
    [ProducesResponseType(typeof(PagedResult<ExternalStockBalanceDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<ExternalStockBalanceDto>>> Balances(
        [FromQuery] string? sku, [FromQuery] string? warehouse,
        [FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize, CancellationToken cancellationToken = default)
    {
        if (!Paging.IsValid(page, pageSize))
        {
            ModelState.AddModelError("pageSize", $"Page must be at least 1 and pageSize must be between 1 and {Paging.MaxPageSize}.");
            return ValidationProblem(ModelState);
        }

        // Codes are stored trimmed and upper case (CatalogCode); one that can't exist simply matches nothing.
        var skuCode = string.IsNullOrWhiteSpace(sku) ? null : sku.Trim().ToUpperInvariant();
        var warehouseCode = string.IsNullOrWhiteSpace(warehouse) ? null : warehouse.Trim().ToUpperInvariant();

        var query = from b in db.InventoryBalances.AsNoTracking()
                    join p in db.Products on b.ProductId equals p.Id
                    join u in db.UnitsOfMeasure on p.UnitOfMeasureId equals u.Id
                    join w in db.Warehouses on b.WarehouseId equals w.Id
                    where p.IsActive && w.IsActive
                          && (skuCode == null || p.Sku == skuCode) && (warehouseCode == null || w.Code == warehouseCode)
                    orderby p.Sku, w.Code
                    select new ExternalStockBalanceDto(p.Sku, p.Name, u.Code, w.Code, b.QuantityOnHand - b.QuantityReserved, b.UpdatedAtUtc);
        return await query.ToPagedResultAsync(page, pageSize, cancellationToken);
    }
}
