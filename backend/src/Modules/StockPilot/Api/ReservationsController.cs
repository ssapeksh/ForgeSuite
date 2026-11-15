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
/// Reservations (P2-5): hold stock, then release it or consume it. Changing them is for inventory operators, like
/// every stock command, with an Idempotency-Key (ADR-005); reading them, which shows who held what, for operators and
/// admins. Phase 5 adds FlowForge reserving through a contract.
/// </summary>
[ApiController]
[Route("api/inventory/reservations")]
public sealed class ReservationsController(StockPilotDbContext db) : ControllerBase
{
    private const string Readers = $"{Roles.Admin},{Roles.InventoryOperator}";

    /// <summary>Holds stock: reserved goes up, available goes down. 409 stock.insufficient when not enough is available.</summary>
    [HttpPost]
    [Authorize(Roles = CatalogAccess.StockKeepers)]
    [Idempotent<StockPilotDbContext>]
    [ProducesResponseType(typeof(StockReservationDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<StockReservationDto>> Reserve(StockReservationInputDto dto, [FromServices] ManageReservations useCase,
        CancellationToken cancellationToken)
    {
        var reservation = await useCase.ReserveAsync(
            new ReserveCommand(dto.ProductId, dto.WarehouseId, dto.Quantity, dto.Reference, dto.Note, dto.ExpiresAtUtc), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = reservation.Id }, await LoadOneAsync(reservation.Id, cancellationToken));
    }

    /// <summary>Gives the held stock back to available. 409 reservation.not_active when it has already ended.</summary>
    [HttpPost("{id:guid}/release")]
    [Authorize(Roles = CatalogAccess.StockKeepers)]
    [Idempotent<StockPilotDbContext>]
    [ProducesResponseType(typeof(StockReservationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<StockReservationDto>> Release(Guid id, [FromServices] ManageReservations useCase, CancellationToken cancellationToken)
    {
        await useCase.ReleaseAsync(id, cancellationToken);
        return await LoadOneAsync(id, cancellationToken);
    }

    /// <summary>
    /// Takes the whole reservation out of stock: on hand and reserved both go down. 409 reservation.not_active when it
    /// has ended, reservation.expired when it's past its expiry time.
    /// </summary>
    [HttpPost("{id:guid}/consume")]
    [Authorize(Roles = CatalogAccess.StockKeepers)]
    [Idempotent<StockPilotDbContext>]
    [ProducesResponseType(typeof(StockReservationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<StockReservationDto>> Consume(Guid id, [FromServices] ManageReservations useCase, CancellationToken cancellationToken)
    {
        await useCase.ConsumeAsync(id, cancellationToken);
        return await LoadOneAsync(id, cancellationToken);
    }

    /// <summary>
    /// Reservations, newest first, filtered by product, warehouse, status and <c>sourceId</c> (e.g. a FlowForge request's
    /// id: the stock held for that request, ADR-008).
    /// </summary>
    [HttpGet]
    [Authorize(Roles = Readers)]
    [ProducesResponseType(typeof(PagedResult<StockReservationDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<StockReservationDto>>> List(
        [FromQuery] Guid? productId, [FromQuery] Guid? warehouseId, [FromQuery] ReservationStatus? status, [FromQuery] Guid? sourceId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize, CancellationToken cancellationToken = default)
    {
        if (!Paging.IsValid(page, pageSize))
        {
            ModelState.AddModelError("pageSize", $"Page must be at least 1 and pageSize must be between 1 and {Paging.MaxPageSize}.");
            return ValidationProblem(ModelState);
        }

        var reservations = db.StockReservations
            .Where(r => productId == null || r.ProductId == productId)
            .Where(r => warehouseId == null || r.WarehouseId == warehouseId)
            .Where(r => status == null || r.Status == status)
            .Where(r => sourceId == null || r.SourceId == sourceId);
        var total = await reservations.CountAsync(cancellationToken);
        var items = await LoadAsync(reservations, (page - 1) * pageSize, pageSize, cancellationToken);
        return new PagedResult<StockReservationDto>(items, page, pageSize, total);
    }

    [HttpGet("{id:guid}")]
    [Authorize(Roles = Readers)]
    [ProducesResponseType(typeof(StockReservationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<StockReservationDto>> Get(Guid id, CancellationToken cancellationToken)
    {
        var reservation = (await LoadAsync(db.StockReservations.Where(r => r.Id == id), skip: 0, take: 1, cancellationToken)).SingleOrDefault();
        return reservation is null ? NotFound() : reservation;
    }

    private async Task<StockReservationDto> LoadOneAsync(Guid id, CancellationToken cancellationToken) =>
        (await LoadAsync(db.StockReservations.Where(r => r.Id == id), skip: 0, take: 1, cancellationToken)).Single();

    /// <summary>A page of reservations (newest first), then their movements in one more query.</summary>
    private async Task<List<StockReservationDto>> LoadAsync(IQueryable<StockReservation> reservations, int skip, int take,
        CancellationToken cancellationToken)
    {
        var headers = await (
                from r in reservations.AsNoTracking()
                join p in db.Products on r.ProductId equals p.Id
                join w in db.Warehouses on r.WarehouseId equals w.Id
                orderby r.CreatedAtUtc descending, r.Id descending
                select new { Reservation = r, p.Sku, WarehouseCode = w.Code })
            .Skip(skip).Take(take).ToListAsync(cancellationToken);

        var ids = headers.Select(h => (Guid?)h.Reservation.Id).ToList();
        var movements = (await db.ProjectMovements(db.StockMovements.AsNoTracking().Where(m => ids.Contains(m.ReservationId)))
            .ToListAsync(cancellationToken)).OrderBy(m => m.Id).ToLookup(m => m.ReservationId); // oldest first, in memory

        return headers.Select(h =>
        {
            var r = h.Reservation;
            return new StockReservationDto(r.Id, r.ProductId, h.Sku, r.WarehouseId, h.WarehouseCode, r.Quantity, r.Status, r.Reference,
                r.Note, r.ExpiresAtUtc, r.ActorId, r.CreatedAtUtc, r.ClosedAtUtc, r.ClosedById, r.SourceType, r.SourceId, r.SourceLine,
                movements[r.Id].ToList());
        }).ToList();
    }
}
