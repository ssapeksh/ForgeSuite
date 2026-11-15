using ForgeSuite.BuildingBlocks.Idempotency;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.Modules.StockPilot.Api.Contracts;
using ForgeSuite.Modules.StockPilot.Application;
using ForgeSuite.Modules.StockPilot.Domain;
using ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.StockPilot.Api;

/// <summary>
/// Warehouse-to-warehouse transfers (P2-4): instant, one product each, all or nothing. Transferring is for inventory
/// operators, like every stock command; reading transfers, which shows who moved what, for operators and admins
/// (decision 4a). Every transfer needs an Idempotency-Key (ADR-005).
/// </summary>
[ApiController]
[Route("api/inventory/transfers")]
public sealed class TransfersController(StockPilotDbContext db) : ControllerBase
{
    private const string Readers = $"{Roles.Admin},{Roles.InventoryOperator}";

    /// <summary>
    /// Moves stock: available stock at the source goes down, the destination goes up, in one transaction.
    /// 409 stock.insufficient when the source hasn't enough available; then nothing changes anywhere.
    /// </summary>
    [HttpPost]
    [Authorize(Roles = CatalogAccess.StockKeepers)]
    [Idempotent<StockPilotDbContext>]
    [ProducesResponseType(typeof(StockTransferDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<StockTransferDto>> Transfer(StockTransferInputDto dto, [FromServices] TransferStock useCase, CancellationToken cancellationToken)
    {
        var transfer = await useCase.TransferAsync(
            new TransferCommand(dto.ProductId, dto.FromWarehouseId, dto.ToWarehouseId, dto.Quantity, dto.Reference, dto.Note), cancellationToken);
        var created = (await LoadAsync(db.StockTransfers.Where(t => t.Id == transfer.Id), skip: 0, take: 1, cancellationToken)).Single();
        return CreatedAtAction(nameof(Get), new { id = transfer.Id }, created);
    }

    /// <summary>
    /// Transfers, newest first. <c>warehouseId</c> matches either side; <c>from</c>/<c>to</c> bound OccurredAtUtc (from
    /// inclusive, to exclusive).
    /// </summary>
    [HttpGet]
    [Authorize(Roles = Readers)]
    [ProducesResponseType(typeof(PagedResult<StockTransferDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<StockTransferDto>>> List(
        [FromQuery] Guid? productId, [FromQuery] Guid? warehouseId, [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to,
        [FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize, CancellationToken cancellationToken = default)
    {
        if (!Paging.IsValid(page, pageSize))
        {
            ModelState.AddModelError("pageSize", $"Page must be at least 1 and pageSize must be between 1 and {Paging.MaxPageSize}.");
            return ValidationProblem(ModelState);
        }

        var transfers = db.StockTransfers
            .Where(t => productId == null || t.ProductId == productId)
            .Where(t => warehouseId == null || t.FromWarehouseId == warehouseId || t.ToWarehouseId == warehouseId)
            .Where(t => (from == null || t.OccurredAtUtc >= from) && (to == null || t.OccurredAtUtc < to));
        var total = await transfers.CountAsync(cancellationToken);
        var items = await LoadAsync(transfers, (page - 1) * pageSize, pageSize, cancellationToken);
        return new PagedResult<StockTransferDto>(items, page, pageSize, total);
    }

    [HttpGet("{id:guid}")]
    [Authorize(Roles = Readers)]
    [ProducesResponseType(typeof(StockTransferDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<StockTransferDto>> Get(Guid id, CancellationToken cancellationToken)
    {
        var transfer = (await LoadAsync(db.StockTransfers.Where(t => t.Id == id), skip: 0, take: 1, cancellationToken)).SingleOrDefault();
        return transfer is null ? NotFound() : transfer;
    }

    /// <summary>A page of transfers (newest first), then their movements in one more query.</summary>
    private async Task<List<StockTransferDto>> LoadAsync(IQueryable<StockTransfer> transfers, int skip, int take, CancellationToken cancellationToken)
    {
        var headers = await (
                from t in transfers.AsNoTracking()
                join p in db.Products on t.ProductId equals p.Id
                join source in db.Warehouses on t.FromWarehouseId equals source.Id
                join destination in db.Warehouses on t.ToWarehouseId equals destination.Id
                orderby t.OccurredAtUtc descending, t.Id descending
                select new { Transfer = t, p.Sku, FromCode = source.Code, ToCode = destination.Code })
            .Skip(skip).Take(take).ToListAsync(cancellationToken);

        var ids = headers.Select(h => (Guid?)h.Transfer.Id).ToList();
        var movements = (await db.ProjectMovements(db.StockMovements.AsNoTracking().Where(m => ids.Contains(m.TransferId)))
            .ToListAsync(cancellationToken)).ToLookup(m => (m.TransferId, m.Type));

        return headers.Select(h =>
        {
            var t = h.Transfer;
            return new StockTransferDto(t.Id, t.ProductId, h.Sku, t.FromWarehouseId, h.FromCode, t.ToWarehouseId, h.ToCode,
                t.Quantity, t.Reference, t.Note, t.ActorId, t.OccurredAtUtc,
                movements[(t.Id, MovementType.TransferOut)].Single(), movements[(t.Id, MovementType.TransferIn)].Single());
        }).ToList();
    }
}
