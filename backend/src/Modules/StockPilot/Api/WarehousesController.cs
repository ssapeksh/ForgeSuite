using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Http;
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

/// <summary>Stock locations. Few of them, so the list isn't paged.</summary>
[ApiController]
[Route("api/warehouses")]
public sealed class WarehousesController(StockPilotDbContext db) : ControllerBase
{
    /// <summary>All warehouses by code. Deactivated ones only with <c>includeInactive=true</c>.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<WarehouseDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<WarehouseDto>> List([FromQuery] bool includeInactive, CancellationToken cancellationToken)
    {
        var query = db.Warehouses.AsNoTracking();
        if (!includeInactive)
            query = query.Where(x => x.IsActive);
        return await Project(query.OrderBy(x => x.Code)).ToListAsync(cancellationToken);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(WarehouseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WarehouseDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var warehouse = await Project(db.Warehouses.AsNoTracking().Where(x => x.Id == id)).SingleOrDefaultAsync(cancellationToken);
        return warehouse is null ? NotFound() : WithETag(warehouse);
    }

    [HttpPost]
    [Authorize(Roles = CatalogAccess.Maintainers)]
    [ProducesResponseType(typeof(WarehouseDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<WarehouseDto>> Create(CreateWarehouseDto dto, [FromServices] CreateWarehouse useCase, CancellationToken cancellationToken)
    {
        var warehouse = await useCase.HandleAsync(new CreateWarehouseCommand(dto.Code, dto.Name, dto.Location), cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = warehouse.Id }, await ReadAsync(warehouse.Id, cancellationToken));
    }

    /// <summary>Change name and location. Needs If-Match (428 without, 412 when stale).</summary>
    [HttpPut("{id:guid}")]
    [Authorize(Roles = CatalogAccess.Maintainers)]
    [ProducesResponseType(typeof(WarehouseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<WarehouseDto> Update(Guid id, UpdateWarehouseDto dto, [FromServices] UpdateWarehouse useCase, CancellationToken cancellationToken)
    {
        await useCase.HandleAsync(id, new UpdateWarehouseCommand(dto.Name, dto.Location), Request.RequiredIfMatch(), cancellationToken);
        return await ReadAsync(id, cancellationToken);
    }

    [HttpPost("{id:guid}/deactivate")]
    [Authorize(Roles = CatalogAccess.Maintainers)]
    [ProducesResponseType(typeof(WarehouseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    public async Task<WarehouseDto> Deactivate(Guid id, [FromServices] ChangeWarehouseActive useCase, CancellationToken cancellationToken)
    {
        await useCase.HandleAsync(id, active: false, Request.OptionalIfMatch(), cancellationToken);
        return await ReadAsync(id, cancellationToken);
    }

    [HttpPost("{id:guid}/reactivate")]
    [Authorize(Roles = CatalogAccess.Maintainers)]
    [ProducesResponseType(typeof(WarehouseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    public async Task<WarehouseDto> Reactivate(Guid id, [FromServices] ChangeWarehouseActive useCase, CancellationToken cancellationToken)
    {
        await useCase.HandleAsync(id, active: true, Request.OptionalIfMatch(), cancellationToken);
        return await ReadAsync(id, cancellationToken);
    }

    private async Task<WarehouseDto> ReadAsync(Guid id, CancellationToken cancellationToken) =>
        WithETag(await Project(db.Warehouses.AsNoTracking().Where(x => x.Id == id)).SingleAsync(cancellationToken));

    private WarehouseDto WithETag(WarehouseDto dto)
    {
        Response.SetETag(dto.ETag);
        return dto;
    }

    private static IQueryable<WarehouseDto> Project(IQueryable<Warehouse> query) =>
        query.Select(w => new WarehouseDto(w.Id, w.Code, w.Name, w.Location, w.IsActive, w.CreatedAtUtc, w.UpdatedAtUtc, w.CreatedBy, w.UpdatedBy,
            EntityTag.Format(EF.Property<byte[]>(w, RowVersionExtensions.PropertyName))));
}
