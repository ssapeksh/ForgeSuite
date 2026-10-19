using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.Core.Api.Contracts;
using ForgeSuite.Modules.Core.Application;
using ForgeSuite.Modules.Core.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.Core.Api;

/// <summary>Who holds which position. A user may hold several positions; exactly one active one is primary.</summary>
[ApiController]
[Route("api/org/assignments")]
[Authorize(Roles = Roles.Admin)]
public sealed class AssignmentsController : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<AssignmentDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<AssignmentDto>> List(
        [FromQuery] Guid? userId, [FromQuery] int? positionId, [FromQuery] bool includeEnded,
        [FromServices] CoreDbContext db, CancellationToken cancellationToken)
    {
        var query = db.PositionAssignments.AsNoTracking();
        if (userId is { } user)
            query = query.Where(x => x.UserId == user);
        if (positionId is { } position)
            query = query.Where(x => x.PositionId == position);
        if (!includeEnded)
            query = query.Where(x => x.EndsOnUtc == null);

        return await query.OrderBy(x => x.Id)
            .Select(a => new AssignmentDto(a.Id, a.UserId, a.PositionId, a.IsPrimary, a.StartsOnUtc, a.EndsOnUtc))
            .ToListAsync(cancellationToken);
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(AssignmentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AssignmentDto>> GetById(int id, [FromServices] CoreDbContext db, CancellationToken cancellationToken)
    {
        var assignment = await db.PositionAssignments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        return assignment is null ? NotFound() : AssignmentDto.From(assignment);
    }

    /// <summary>Assign a user to a position. Their first assignment is always primary.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(AssignmentDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AssignmentDto>> Assign(
        AssignPositionDto dto, [FromServices] AssignPosition useCase, CancellationToken cancellationToken)
    {
        var assignment = await useCase.HandleAsync(new AssignPositionCommand(dto.UserId, dto.PositionId, dto.MakePrimary), cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = assignment.Id }, AssignmentDto.From(assignment));
    }

    /// <summary>End an assignment. Ending the primary while others remain requires NewPrimaryAssignmentId.</summary>
    [HttpPost("{id:int}/end")]
    [ProducesResponseType(typeof(AssignmentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<AssignmentDto> End(
        int id, EndAssignmentDto? dto, [FromServices] EndAssignment useCase, CancellationToken cancellationToken) =>
        AssignmentDto.From(await useCase.HandleAsync(new EndAssignmentCommand(id, dto?.NewPrimaryAssignmentId), cancellationToken));

    [HttpPost("{id:int}/make-primary")]
    [ProducesResponseType(typeof(AssignmentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<AssignmentDto> MakePrimary(int id, [FromServices] MakeAssignmentPrimary useCase, CancellationToken cancellationToken) =>
        AssignmentDto.From(await useCase.HandleAsync(id, cancellationToken));
}
