using ForgeSuite.BuildingBlocks.Idempotency;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.BuildingBlocks.Persistence;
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
/// The stock ledger (ADR-015). Moving stock is for inventory operators (Phase 2 decision 4a); balances and low stock are
/// readable by any active account; movement history, which shows who moved what, by operators and admins (decision 3a).
/// Every stock command needs an Idempotency-Key (ADR-005), so a retried request is applied once and answered the same.
/// </summary>
[ApiController]
[Route("api/inventory")]
public sealed class InventoryController(StockPilotDbContext db) : ControllerBase
{
    private const string HistoryReaders = $"{Roles.Admin},{Roles.InventoryOperator}";

    /// <summary>Stock arrives: quantity on hand goes up. 201 with the movement and the balance after it.</summary>
    [HttpPost("receipts")]
    [Authorize(Roles = Roles.InventoryOperator)]
    [Idempotent<StockPilotDbContext>]
    [ProducesResponseType(typeof(StockMovementDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<StockMovementDto>> Receive(StockMovementInputDto dto, [FromServices] RecordStockMovement useCase, CancellationToken cancellationToken) =>
        await CreatedAsync(await useCase.ReceiveAsync(ToCommand(dto), cancellationToken), cancellationToken);

    /// <summary>Stock leaves. Only what's available (on hand minus reserved) can be issued: otherwise 409 stock.insufficient.</summary>
    [HttpPost("issues")]
    [Authorize(Roles = Roles.InventoryOperator)]
    [Idempotent<StockPilotDbContext>]
    [ProducesResponseType(typeof(StockMovementDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<StockMovementDto>> Issue(StockMovementInputDto dto, [FromServices] RecordStockMovement useCase, CancellationToken cancellationToken) =>
        await CreatedAsync(await useCase.IssueAsync(ToCommand(dto), cancellationToken), cancellationToken);

    /// <summary>A correction with a reason. Out is limited to what's available, like an issue.</summary>
    [HttpPost("adjustments")]
    [Authorize(Roles = Roles.InventoryOperator)]
    [Idempotent<StockPilotDbContext>]
    [ProducesResponseType(typeof(StockMovementDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<StockMovementDto>> Adjust(StockAdjustmentInputDto dto, [FromServices] RecordStockMovement useCase, CancellationToken cancellationToken)
    {
        var movement = await useCase.AdjustAsync(new StockCommand(dto.ProductId, dto.WarehouseId, dto.Quantity, dto.Reference, dto.Note),
            dto.Direction, dto.ReasonId, cancellationToken);
        return await CreatedAsync(movement, cancellationToken);
    }

    /// <summary>Balances by product SKU, then warehouse code. Filter by product and/or warehouse.</summary>
    [HttpGet("balances")]
    [ProducesResponseType(typeof(PagedResult<InventoryBalanceDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<InventoryBalanceDto>>> Balances(
        [FromQuery] Guid? productId, [FromQuery] Guid? warehouseId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize, CancellationToken cancellationToken = default)
    {
        if (!Paging.IsValid(page, pageSize))
            return InvalidPaging();

        var query = from b in db.InventoryBalances.AsNoTracking()
                    join p in db.Products on b.ProductId equals p.Id
                    join u in db.UnitsOfMeasure on p.UnitOfMeasureId equals u.Id
                    join w in db.Warehouses on b.WarehouseId equals w.Id
                    where (productId == null || b.ProductId == productId) && (warehouseId == null || b.WarehouseId == warehouseId)
                    orderby p.Sku, w.Code
                    select new InventoryBalanceDto(p.Id, p.Sku, p.Name, u.Code, w.Id, w.Code,
                        b.QuantityOnHand, b.QuantityReserved, b.QuantityOnHand - b.QuantityReserved, b.UpdatedAtUtc);
        return await query.ToPagedResultAsync(page, pageSize, cancellationToken);
    }

    /// <summary>
    /// Active products whose total available stock across all warehouses is at or below their reorder threshold,
    /// including products with no stock anywhere. Ordered by how far below the threshold they are.
    /// </summary>
    [HttpGet("low-stock")]
    [ProducesResponseType(typeof(PagedResult<LowStockDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<LowStockDto>>> LowStock(
        [FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize, CancellationToken cancellationToken = default)
    {
        if (!Paging.IsValid(page, pageSize))
            return InvalidPaging();

        var query = from p in db.Products.AsNoTracking()
                    where p.IsActive
                    join u in db.UnitsOfMeasure on p.UnitOfMeasureId equals u.Id
                    let onHand = db.InventoryBalances.Where(b => b.ProductId == p.Id).Sum(b => (decimal?)b.QuantityOnHand) ?? 0
                    let available = db.InventoryBalances.Where(b => b.ProductId == p.Id).Sum(b => (decimal?)(b.QuantityOnHand - b.QuantityReserved)) ?? 0
                    where available <= p.ReorderThreshold
                    orderby available - p.ReorderThreshold, p.Sku
                    select new LowStockDto(p.Id, p.Sku, p.Name, u.Code, p.ReorderThreshold, onHand, available);
        return await query.ToPagedResultAsync(page, pageSize, cancellationToken);
    }

    /// <summary>The ledger, newest first. <c>from</c>/<c>to</c> bound OccurredAtUtc (from inclusive, to exclusive).</summary>
    [HttpGet("movements")]
    [Authorize(Roles = HistoryReaders)]
    [ProducesResponseType(typeof(PagedResult<StockMovementDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<StockMovementDto>>> Movements(
        [FromQuery] Guid? productId, [FromQuery] Guid? warehouseId, [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to,
        [FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize, CancellationToken cancellationToken = default)
    {
        if (!Paging.IsValid(page, pageSize))
            return InvalidPaging();

        var movements = db.StockMovements.AsNoTracking()
            .Where(m => (productId == null || m.ProductId == productId) && (warehouseId == null || m.WarehouseId == warehouseId))
            .Where(m => (from == null || m.OccurredAtUtc >= from) && (to == null || m.OccurredAtUtc < to));
        return await Project(movements.OrderByDescending(m => m.OccurredAtUtc).ThenByDescending(m => m.Id))
            .ToPagedResultAsync(page, pageSize, cancellationToken);
    }

    [HttpGet("movements/{id:long}")]
    [Authorize(Roles = HistoryReaders)]
    [ProducesResponseType(typeof(StockMovementDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<StockMovementDto>> Movement(long id, CancellationToken cancellationToken)
    {
        var movement = await Project(db.StockMovements.AsNoTracking().Where(m => m.Id == id)).SingleOrDefaultAsync(cancellationToken);
        return movement is null ? NotFound() : movement;
    }

    private static StockCommand ToCommand(StockMovementInputDto dto) => new(dto.ProductId, dto.WarehouseId, dto.Quantity, dto.Reference, dto.Note);

    private async Task<ActionResult<StockMovementDto>> CreatedAsync(StockMovement movement, CancellationToken cancellationToken) =>
        CreatedAtAction(nameof(Movement), new { id = movement.Id },
            await Project(db.StockMovements.AsNoTracking().Where(m => m.Id == movement.Id)).SingleAsync(cancellationToken));

    private ActionResult InvalidPaging()
    {
        ModelState.AddModelError("pageSize", $"Page must be at least 1 and pageSize must be between 1 and {Paging.MaxPageSize}.");
        return ValidationProblem(ModelState);
    }

    private IQueryable<StockMovementDto> Project(IQueryable<StockMovement> movements) =>
        from m in movements
        join p in db.Products on m.ProductId equals p.Id
        join w in db.Warehouses on m.WarehouseId equals w.Id
        select new StockMovementDto(m.Id, p.Id, p.Sku, w.Id, w.Code, m.Type, m.Quantity, m.OnHandAfter, m.ReservedAfter,
            m.OnHandAfter - m.ReservedAfter,
            db.AdjustmentReasons.Where(r => r.Id == m.AdjustmentReasonId).Select(r => r.Code).SingleOrDefault(),
            m.Reference, m.Note, m.ActorId, m.OccurredAtUtc);
}
