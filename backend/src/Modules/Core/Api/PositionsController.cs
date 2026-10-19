using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.Core.Api.Contracts;
using ForgeSuite.Modules.Core.Application;
using ForgeSuite.Modules.Core.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.Core.Api;

[ApiController]
[Route("api/org/positions")]
public sealed class PositionsController : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<PositionDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<PositionDto>> List(
        [FromQuery] int? departmentId, [FromServices] CoreDbContext db, CancellationToken cancellationToken)
    {
        var query = db.Positions.AsNoTracking();
        if (departmentId is { } id)
            query = query.Where(x => x.DepartmentId == id);

        return await query.OrderBy(x => x.DepartmentId).ThenByDescending(x => x.Rank).ThenBy(x => x.Title)
            .Select(p => new PositionDto(p.Id, p.DepartmentId, p.Title, p.Rank, p.ReportsToPositionId, p.IsActive))
            .ToListAsync(cancellationToken);
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(PositionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PositionDto>> GetById(int id, [FromServices] CoreDbContext db, CancellationToken cancellationToken)
    {
        var position = await db.Positions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        return position is null ? NotFound() : PositionDto.From(position);
    }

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
        return CreatedAtAction(nameof(GetById), new { id = position.Id }, PositionDto.From(position));
    }

    /// <summary>Update title/rank, move department, or re-point ReportsTo. A reporting loop returns 409 position.cycle.</summary>
    [HttpPut("{id:int}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(PositionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<PositionDto> Update(
        int id, UpdatePositionDto dto, [FromServices] UpdatePosition useCase, CancellationToken cancellationToken) =>
        PositionDto.From(await useCase.HandleAsync(
            new UpdatePositionCommand(id, dto.DepartmentId, dto.Title, dto.Rank, dto.ReportsToPositionId), cancellationToken));

    [HttpPost("{id:int}/deactivate")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(PositionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<PositionDto> Deactivate(int id, [FromServices] DeactivatePosition useCase, CancellationToken cancellationToken) =>
        PositionDto.From(await useCase.HandleAsync(id, cancellationToken));
}
