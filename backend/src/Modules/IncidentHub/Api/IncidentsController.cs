using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Http;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.IncidentHub.Api.Contracts;
using ForgeSuite.Modules.IncidentHub.Application;
using ForgeSuite.Modules.IncidentHub.Domain;
using ForgeSuite.Modules.IncidentHub.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.IncidentHub.Api;

/// <summary>
/// Incidents (Phase 3, ADR-017). Commands go through the Application use cases; reads are read-only projections that
/// start from <see cref="Visible"/>: an incident the caller may not see is never listed or counted, and reading it
/// answers 404 exactly like an id that doesn't exist (the ADR-013 pattern).
/// </summary>
[ApiController]
[Route("api/incidents")]
public sealed class IncidentsController(IncidentHubDbContext db, CurrentIncidentViewer viewer, TimeProvider clock) : ControllerBase
{
    private async Task<IQueryable<Incident>> Visible(CancellationToken cancellationToken) =>
        db.Incidents.VisibleTo(await viewer.GetAsync(cancellationToken));

    /// <summary>Report an incident. Any active account; the SLA deadlines are set now, from the policy that applies.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(IncidentDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<IncidentDto>> Report([FromBody] ReportIncidentDto dto, [FromServices] ReportIncident useCase,
        CancellationToken cancellationToken)
    {
        var incident = await useCase.HandleAsync(
            new ReportIncidentCommand(dto.Title, dto.Description, dto.CategoryId, dto.Priority ?? IncidentPriority.P3Medium), cancellationToken);
        var created = await Project((await Visible(cancellationToken)).Where(x => x.Id == incident.Id)).SingleAsync(cancellationToken);
        Response.SetETag(created.ETag);
        return CreatedAtAction(nameof(GetById), new { id = incident.Id }, created);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(IncidentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IncidentDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var dto = await Project((await Visible(cancellationToken)).Where(x => x.Id == id)).SingleOrDefaultAsync(cancellationToken);
        if (dto is null)
            return NotFound();
        Response.SetETag(dto.ETag);
        return dto;
    }

    /// <summary>
    /// The incidents you may see, newest first. Filters combine: <c>status</c>, <c>priority</c>, <c>categoryId</c>,
    /// <c>assigneeId</c>, <c>unassigned</c>, <c>reportedByMe</c>, <c>assignedToMe</c>, <c>overdue</c> (open and past a
    /// deadline right now).
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<IncidentDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<IncidentDto>>> List([FromQuery] IncidentStatus? status, [FromQuery] IncidentPriority? priority,
        [FromQuery] int? categoryId, [FromQuery] Guid? assigneeId, [FromQuery] bool unassigned = false, [FromQuery] bool reportedByMe = false,
        [FromQuery] bool assignedToMe = false, [FromQuery] bool overdue = false, [FromQuery] int page = 1,
        [FromQuery] int pageSize = Paging.DefaultPageSize, CancellationToken cancellationToken = default)
    {
        if (!Paging.IsValid(page, pageSize))
        {
            ModelState.AddModelError(nameof(pageSize), $"Page must be at least 1 and pageSize must be between 1 and {Paging.MaxPageSize}.");
            return ValidationProblem(ModelState);
        }

        var me = (await viewer.GetAsync(cancellationToken)).UserId;
        var query = await Visible(cancellationToken);
        if (status is { } s)
            query = query.Where(x => x.Status == s);
        if (priority is { } p)
            query = query.Where(x => x.Priority == p);
        if (categoryId is { } c)
            query = query.Where(x => x.CategoryId == c);
        if (assigneeId is { } a)
            query = query.Where(x => x.AssigneeId == a);
        if (unassigned)
            query = query.Where(x => x.AssigneeId == null);
        if (reportedByMe)
            query = query.Where(x => x.ReportedBy == me);
        if (assignedToMe)
            query = query.Where(x => x.AssigneeId == me);
        if (overdue)
            query = query.Where(IncidentQueries.OverdueAt(clock.GetUtcNow()));

        return await Project(query.OrderByDescending(x => x.IncidentNumber)).ToPagedResultAsync(page, pageSize, cancellationToken);
    }

    /// <summary>The incident's status history, oldest first (the same visibility as the incident).</summary>
    [HttpGet("{id:guid}/history")]
    [ProducesResponseType(typeof(IReadOnlyList<IncidentStatusChangeDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<IncidentStatusChangeDto>>> History(Guid id, CancellationToken cancellationToken)
    {
        if (!await (await Visible(cancellationToken)).AnyAsync(x => x.Id == id, cancellationToken))
            return NotFound();

        return await db.IncidentStatusHistory.AsNoTracking()
            .Where(x => x.IncidentId == id)
            .OrderBy(x => x.OccurredAtUtc).ThenBy(x => x.Id)
            .Select(x => new IncidentStatusChangeDto(x.FromStatus, x.ToStatus, x.ActorId, x.Note, x.OccurredAtUtc))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Who incidents can be assigned to: the support department's members (ADR-017 decision 3a).</summary>
    [HttpGet("assignees")]
    [Authorize(Roles = IncidentAccess.Support)]
    [ProducesResponseType(typeof(IReadOnlyList<AssigneeDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<AssigneeDto>> Assignees([FromServices] SupportTeam team, CancellationToken cancellationToken) =>
        (await team.MembersAsync(cancellationToken)).Select(m => new AssigneeDto(m.UserId, m.DisplayName, m.PositionTitles)).ToList();

    private IQueryable<IncidentDto> Project(IQueryable<Incident> query)
    {
        var now = clock.GetUtcNow();
        return query.AsNoTracking().Select(x => new IncidentDto(
            x.Id,
            Incident.FormatNumber(x.IncidentNumber), // formatted client-side on the fetched number (final projection)
            x.Title, x.Description, x.CategoryId,
            db.IncidentCategories.Where(c => c.Id == x.CategoryId).Select(c => c.Name).Single(),
            x.Priority, x.Status, x.ReportedBy, x.AssigneeId, x.SlaPolicyId,
            x.ResponseDueAtUtc, x.ResolutionDueAtUtc, x.FirstRespondedAtUtc, x.ResolvedAtUtc, x.ClosedAtUtc,
            x.Status != IncidentStatus.Resolved && x.Status != IncidentStatus.Closed
                && ((x.FirstRespondedAtUtc == null && x.ResponseDueAtUtc < now) || x.ResolutionDueAtUtc < now),
            x.CreatedAtUtc, x.UpdatedAtUtc,
            EntityTag.Format(EF.Property<byte[]>(x, RowVersionExtensions.PropertyName))));
    }
}

/// <summary>Who may work on incidents (ADR-017 decision 5): support agents and admins.</summary>
internal static class IncidentAccess
{
    public const string Support = $"{Roles.Admin},{Roles.SupportAgent}";
}
