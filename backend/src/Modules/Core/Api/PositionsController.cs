using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Http;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.Core.Api.Contracts;
using ForgeSuite.Modules.Core.Application;
using ForgeSuite.Modules.Core.Domain;
using ForgeSuite.Modules.Core.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.Core.Api;

/// <summary>
/// Positions and their reporting lines (ADR-009). Edits are optimistic since P6-4b (ADR-004 amendment): PUT needs
/// If-Match (428 without, 412 when stale); deactivate and reactivate check it when sent. Every position in a list
/// carries its own version, so a screen can edit straight from the list.
/// </summary>
[ApiController]
[Route("api/org/positions")]
public sealed class PositionsController(CoreDbContext db) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<PositionDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<PositionDto>> List([FromQuery] int? departmentId, CancellationToken cancellationToken)
    {
        var query = db.Positions.AsNoTracking();
        if (departmentId is { } id)
            query = query.Where(x => x.DepartmentId == id);

        return await Project(query).ToListAsync(cancellationToken);
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(PositionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PositionDto>> GetById(int id, CancellationToken cancellationToken) =>
        await FindAsync(id, cancellationToken) is { } dto ? WithETag(dto) : NotFound();

    [HttpPost]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(PositionDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PositionDto>> Create(
        CreatePositionDto dto, [FromServices] CreatePosition useCase, CancellationToken cancellationToken)
    {
        var position = await useCase.HandleAsync(
            new CreatePositionCommand(dto.DepartmentId, dto.Title, dto.Rank, dto.ReportsToPositionId), cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = position.Id }, WithETag(await SavedAsync(position.Id, cancellationToken)));
    }

    /// <summary>Update title/rank, move department, or re-point ReportsTo. Needs If-Match. A reporting loop returns 409 position.cycle.</summary>
    [HttpPut("{id:int}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(PositionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<PositionDto> Update(int id, UpdatePositionDto dto, [FromServices] UpdatePosition useCase, CancellationToken cancellationToken)
    {
        await useCase.HandleAsync(
            new UpdatePositionCommand(id, dto.DepartmentId, dto.Title, dto.Rank, dto.ReportsToPositionId, Request.RequiredIfMatch()), cancellationToken);
        return WithETag(await SavedAsync(id, cancellationToken));
    }

    /// <summary>Only with no holders and nothing reporting to it (409 otherwise). If-Match checked when sent.</summary>
    [HttpPost("{id:int}/deactivate")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(PositionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    public async Task<PositionDto> Deactivate(int id, [FromServices] DeactivatePosition useCase, CancellationToken cancellationToken)
    {
        await useCase.HandleAsync(id, Request.OptionalIfMatch(), cancellationToken);
        return WithETag(await SavedAsync(id, cancellationToken));
    }

    /// <summary>
    /// Back in use (P6-4b). Its department, and the position it reports to, must be active (409 position.department_inactive,
    /// position.manager_inactive). If-Match checked when sent.
    /// </summary>
    [HttpPost("{id:int}/reactivate")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(PositionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    public async Task<PositionDto> Reactivate(int id, [FromServices] ReactivatePosition useCase, CancellationToken cancellationToken)
    {
        await useCase.HandleAsync(id, Request.OptionalIfMatch(), cancellationToken);
        return WithETag(await SavedAsync(id, cancellationToken));
    }

    private PositionDto WithETag(PositionDto dto)
    {
        Response.SetETag(dto.ETag);
        return dto;
    }

    private Task<PositionDto?> FindAsync(int id, CancellationToken cancellationToken) =>
        Project(db.Positions.AsNoTracking().Where(x => x.Id == id)).SingleOrDefaultAsync(cancellationToken);

    private async Task<PositionDto> SavedAsync(int id, CancellationToken cancellationToken) =>
        await FindAsync(id, cancellationToken) ?? throw new InvalidOperationException($"Position {id} was saved but can't be read back.");

    /// <summary>By department, senior first, then title (as before P6-4b), with who created and last changed each one.</summary>
    private IQueryable<PositionDto> Project(IQueryable<Position> positions) =>
        from p in positions
        join c in db.AppUsers on p.CreatedBy equals c.Id into creators
        from c in creators.DefaultIfEmpty()
        join m in db.AppUsers on p.UpdatedBy equals m.Id into changers
        from m in changers.DefaultIfEmpty()
        orderby p.DepartmentId, p.Rank descending, p.Title
        select new PositionDto(p.Id, p.DepartmentId, p.Title, p.Rank, p.ReportsToPositionId, p.IsActive, p.CreatedBy, c == null ? null : c.DisplayName,
            p.UpdatedBy, m == null ? null : m.DisplayName, EntityTag.Format(EF.Property<byte[]>(p, RowVersionExtensions.PropertyName)));
}
