using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.Core.Api.Contracts;
using ForgeSuite.Modules.Core.Application;
using ForgeSuite.Modules.Core.Domain;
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
public sealed class AssignmentsController(CoreDbContext db) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<AssignmentDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<AssignmentDto>> List(
        [FromQuery] Guid? userId, [FromQuery] int? positionId, [FromQuery] bool includeEnded, CancellationToken cancellationToken)
    {
        var query = db.PositionAssignments.AsNoTracking();
        if (userId is { } user)
            query = query.Where(x => x.UserId == user);
        if (positionId is { } position)
            query = query.Where(x => x.PositionId == position);
        if (!includeEnded)
            query = query.Where(x => x.EndsOnUtc == null);

        return await Project(query).ToListAsync(cancellationToken);
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(AssignmentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AssignmentDto>> GetById(int id, CancellationToken cancellationToken) =>
        await FindAsync(id, cancellationToken) is { } dto ? dto : NotFound();

    /// <summary>Assign a user to a position. Their first assignment is always primary.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(AssignmentDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AssignmentDto>> Assign(
        AssignPositionDto dto, [FromServices] AssignPosition useCase, CancellationToken cancellationToken)
    {
        var assignment = await useCase.HandleAsync(new AssignPositionCommand(dto.UserId, dto.PositionId, dto.MakePrimary), cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = assignment.Id }, await SavedAsync(assignment.Id, cancellationToken));
    }

    /// <summary>End an assignment. Ending the primary while others remain requires NewPrimaryAssignmentId.</summary>
    [HttpPost("{id:int}/end")]
    [ProducesResponseType(typeof(AssignmentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<AssignmentDto> End(int id, EndAssignmentDto? dto, [FromServices] EndAssignment useCase, CancellationToken cancellationToken)
    {
        var ended = await useCase.HandleAsync(new EndAssignmentCommand(id, dto?.NewPrimaryAssignmentId), cancellationToken);
        return await SavedAsync(ended.Id, cancellationToken);
    }

    /// <summary>
    /// Make this assignment the user's primary one (the previous primary stops being primary). Two admins promoting
    /// different assignments of one user at the same moment: one wins, the other gets 409 (the one-primary unique index).
    /// </summary>
    [HttpPost("{id:int}/make-primary")]
    [ProducesResponseType(typeof(AssignmentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<AssignmentDto> MakePrimary(int id, [FromServices] MakeAssignmentPrimary useCase, CancellationToken cancellationToken)
    {
        var primary = await useCase.HandleAsync(id, cancellationToken);
        return await SavedAsync(primary.Id, cancellationToken);
    }

    private Task<AssignmentDto?> FindAsync(int id, CancellationToken cancellationToken) =>
        Project(db.PositionAssignments.AsNoTracking().Where(x => x.Id == id)).SingleOrDefaultAsync(cancellationToken);

    /// <summary>A command's answer: the assignment it just saved, read back with its names.</summary>
    private async Task<AssignmentDto> SavedAsync(int id, CancellationToken cancellationToken) =>
        await FindAsync(id, cancellationToken) ?? throw new InvalidOperationException($"Assignment {id} was saved but can't be read back.");

    /// <summary>
    /// Names from the same module, in one query: the user, the position and its department, and the people who assigned
    /// and last changed it (left joins: the system, Guid.Empty, has no user row). Oldest first, as before P6-4a.
    /// </summary>
    private IQueryable<AssignmentDto> Project(IQueryable<PositionAssignment> assignments) =>
        from a in assignments
        join u in db.AppUsers on a.UserId equals u.Id
        join p in db.Positions on a.PositionId equals p.Id
        join d in db.Departments on p.DepartmentId equals d.Id
        join c in db.AppUsers on a.CreatedBy equals c.Id into creators
        from c in creators.DefaultIfEmpty()
        join m in db.AppUsers on a.UpdatedBy equals m.Id into changers
        from m in changers.DefaultIfEmpty()
        orderby a.Id
        select new AssignmentDto(a.Id, a.UserId, u.DisplayName, a.PositionId, p.Title, d.Id, d.Name, a.IsPrimary, a.StartsOnUtc, a.EndsOnUtc,
            a.CreatedBy, c == null ? null : c.DisplayName, a.UpdatedBy, m == null ? null : m.DisplayName);
}
