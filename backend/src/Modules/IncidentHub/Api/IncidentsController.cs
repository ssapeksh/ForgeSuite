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
public sealed class IncidentsController(IncidentHubDbContext db, CurrentIncidentViewer viewer, PeopleNames people, TimeProvider clock)
    : ControllerBase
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
        var created = await NamedAsync(
            await Project((await Visible(cancellationToken)).Where(x => x.Id == incident.Id)).SingleAsync(cancellationToken), cancellationToken);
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
        return await NamedAsync(dto, cancellationToken);
    }

    /// <summary>
    /// The incidents you may see, newest first. Filters combine: <c>status</c>, <c>priority</c>, <c>categoryId</c>,
    /// <c>assigneeId</c>, <c>unassigned</c>, <c>reportedByMe</c>, <c>assignedToMe</c>, <c>open</c> (not Resolved or Closed),
    /// <c>overdue</c> (open and past a deadline right now).
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<IncidentDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<IncidentDto>>> List([FromQuery] IncidentStatus? status, [FromQuery] IncidentPriority? priority,
        [FromQuery] int? categoryId, [FromQuery] Guid? assigneeId, [FromQuery] bool unassigned = false, [FromQuery] bool reportedByMe = false,
        [FromQuery] bool assignedToMe = false, [FromQuery] bool open = false, [FromQuery] bool overdue = false, [FromQuery] int page = 1,
        [FromQuery] int pageSize = Paging.DefaultPageSize, CancellationToken cancellationToken = default)
    {
        if (!Paging.IsValid(page, pageSize))
            return InvalidPaging();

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
        if (open)
            query = query.Where(IncidentQueries.Open());
        if (overdue)
            query = query.Where(IncidentQueries.OverdueAt(clock.GetUtcNow()));

        return await NamedAsync(await Project(query.OrderByDescending(x => x.IncidentNumber)).ToPagedResultAsync(page, pageSize, cancellationToken),
            cancellationToken);
    }

    // ---------- SLA queues and escalation (P3-2, ADR-017 §7) ----------

    /// <summary>Open incidents past a deadline they haven't met, the most overdue first (only those you may see).</summary>
    [HttpGet("sla/overdue")]
    [ProducesResponseType(typeof(PagedResult<IncidentDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<IncidentDto>>> Overdue([FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (!Paging.IsValid(page, pageSize))
            return InvalidPaging();

        var now = clock.GetUtcNow();
        var query = (await Visible(cancellationToken)).Where(IncidentQueries.OverdueAt(now));
        return await NamedAsync(
            await Project(query.OrderBy(IncidentQueries.NextDeadline()).ThenBy(x => x.IncidentNumber)).ToPagedResultAsync(page, pageSize, cancellationToken),
            cancellationToken);
    }

    /// <summary>Open incidents with a deadline in the next <c>withinMinutes</c> (1–10080, default 60) that hasn't passed yet, nearest first.</summary>
    [HttpGet("sla/approaching")]
    [ProducesResponseType(typeof(PagedResult<IncidentDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<IncidentDto>>> Approaching([FromQuery] int withinMinutes = 60, [FromQuery] int page = 1,
        [FromQuery] int pageSize = Paging.DefaultPageSize, CancellationToken cancellationToken = default)
    {
        if (withinMinutes is < 1 or > 7 * 24 * 60)
        {
            ModelState.AddModelError(nameof(withinMinutes), "withinMinutes must be between 1 and 10080 (one week).");
            return ValidationProblem(ModelState);
        }
        if (!Paging.IsValid(page, pageSize))
            return InvalidPaging();

        var now = clock.GetUtcNow();
        var query = (await Visible(cancellationToken)).Where(IncidentQueries.ApproachingAt(now, now.AddMinutes(withinMinutes)));
        return await NamedAsync(
            await Project(query.OrderBy(IncidentQueries.NextDeadline()).ThenBy(x => x.IncidentNumber)).ToPagedResultAsync(page, pageSize, cancellationToken),
            cancellationToken);
    }

    /// <summary>Incidents escalated to a position you hold now, the most recently escalated first.</summary>
    [HttpGet("escalated-to-me")]
    [ProducesResponseType(typeof(PagedResult<IncidentDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<IncidentDto>>> EscalatedToMe([FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (!Paging.IsValid(page, pageSize))
            return InvalidPaging();

        var me = await viewer.GetAsync(cancellationToken);
        var myPositions = me.PositionIds.ToList();
        var query = (await Visible(cancellationToken)).EscalatedTo(me)
            .OrderByDescending(x => x.Escalations.Where(e => e.TargetPositionId != null && myPositions.Contains(e.TargetPositionId.Value))
                .Max(e => e.EscalatedAtUtc))
            .ThenByDescending(x => x.IncidentNumber);
        return await NamedAsync(await Project(query).ToPagedResultAsync(page, pageSize, cancellationToken), cancellationToken);
    }

    /// <summary>The incident's escalation records, oldest first (the same visibility as the incident).</summary>
    [HttpGet("{id:guid}/escalations")]
    [ProducesResponseType(typeof(IReadOnlyList<EscalationRecordDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<EscalationRecordDto>>> Escalations(Guid id, CancellationToken cancellationToken)
    {
        if (!await (await Visible(cancellationToken)).AnyAsync(x => x.Id == id, cancellationToken))
            return NotFound();

        var records = await db.EscalationRecords.AsNoTracking().Where(x => x.IncidentId == id)
            .OrderBy(x => x.EscalatedAtUtc).ThenBy(x => x.Id)
            .Select(x => new EscalationRecordDto(x.Id, x.TargetType, x.Stage, x.DueAtUtc, x.EscalatedAtUtc, x.TriggeredBy, x.ActorId,
                x.TargetPositionId, x.Action))
            .ToListAsync(cancellationToken);
        var name = await people.ForAsync(records.Select(r => r.ActorId), cancellationToken);
        return records.Select(r => r with { ActorName = name(r.ActorId) }).ToList();
    }

    /// <summary>Escalate by hand (support): records the next stage of the resolution target now. 409 when every stage is recorded.</summary>
    [HttpPost("{id:guid}/escalate")]
    [Authorize(Roles = IncidentAccess.Support)]
    [ProducesResponseType(typeof(EscalationRecordDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<EscalationRecordDto>> Escalate(Guid id, [FromBody] EscalateIncidentDto dto, [FromServices] EscalateIncident useCase,
        CancellationToken cancellationToken)
    {
        var x = await useCase.HandleAsync(id, dto.Reason, cancellationToken);
        var name = await people.ForAsync([x.ActorId], cancellationToken);
        return CreatedAtAction(nameof(Escalations), new { id },
            new EscalationRecordDto(x.Id, x.TargetType, x.Stage, x.DueAtUtc, x.EscalatedAtUtc, x.TriggeredBy, x.ActorId, x.TargetPositionId, x.Action)
            {
                ActorName = name(x.ActorId),
            });
    }

    private ActionResult InvalidPaging()
    {
        ModelState.AddModelError("pageSize", $"Page must be at least 1 and pageSize must be between 1 and {Paging.MaxPageSize}.");
        return ValidationProblem(ModelState);
    }

    /// <summary>The incident's status history, oldest first (the same visibility as the incident).</summary>
    [HttpGet("{id:guid}/history")]
    [ProducesResponseType(typeof(IReadOnlyList<IncidentStatusChangeDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<IncidentStatusChangeDto>>> History(Guid id, CancellationToken cancellationToken)
    {
        if (!await (await Visible(cancellationToken)).AnyAsync(x => x.Id == id, cancellationToken))
            return NotFound();

        var changes = await db.IncidentStatusHistory.AsNoTracking()
            .Where(x => x.IncidentId == id)
            .OrderBy(x => x.OccurredAtUtc).ThenBy(x => x.Id)
            .Select(x => new IncidentStatusChangeDto(x.FromStatus, x.ToStatus, x.ActorId, x.Note, x.OccurredAtUtc))
            .ToListAsync(cancellationToken);
        var name = await people.ForAsync(changes.Select(c => (Guid?)c.ActorId), cancellationToken);
        return changes.Select(c => c with { ActorName = name(c.ActorId) }).ToList();
    }

    // ---------- Lifecycle (P3-1b, ADR-017 transition table). Every command needs If-Match: 428 without, 412 stale. ----------

    /// <summary>Assign or reassign to a member of the support team. The first assignment meets the response target.</summary>
    [HttpPost("{id:guid}/assign")]
    [Authorize(Roles = IncidentAccess.Support)]
    [ProducesResponseType(typeof(IncidentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public Task<IncidentDto> Assign(Guid id, [FromBody] AssignIncidentDto dto, [FromServices] ChangeIncident useCase, CancellationToken cancellationToken) =>
        ChangeAsync(id, new AssignIncident(dto.AssigneeId!.Value), useCase, cancellationToken);

    /// <summary>Start work: Assigned → InProgress. The assignee (or an Admin).</summary>
    [HttpPost("{id:guid}/start")]
    [Authorize(Roles = IncidentAccess.Support)]
    [ProducesResponseType(typeof(IncidentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public Task<IncidentDto> Start(Guid id, [FromServices] ChangeIncident useCase, CancellationToken cancellationToken) =>
        ChangeAsync(id, new StartIncident(), useCase, cancellationToken);

    /// <summary>Resolve: InProgress → Resolved, saying what fixed it. The assignee (or an Admin).</summary>
    [HttpPost("{id:guid}/resolve")]
    [Authorize(Roles = IncidentAccess.Support)]
    [ProducesResponseType(typeof(IncidentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public Task<IncidentDto> Resolve(Guid id, [FromBody] IncidentNoteDto dto, [FromServices] ChangeIncident useCase, CancellationToken cancellationToken) =>
        ChangeAsync(id, new ResolveIncident(dto.Note), useCase, cancellationToken);

    /// <summary>Reopen: Resolved → InProgress, saying why. The reporter or support. The deadline doesn't move.</summary>
    [HttpPost("{id:guid}/reopen")]
    [ProducesResponseType(typeof(IncidentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public Task<IncidentDto> Reopen(Guid id, [FromBody] IncidentNoteDto dto, [FromServices] ChangeIncident useCase, CancellationToken cancellationToken) =>
        ChangeAsync(id, new ReopenIncident(dto.Note), useCase, cancellationToken);

    /// <summary>Close: Resolved → Closed (final). The reporter or support.</summary>
    [HttpPost("{id:guid}/close")]
    [ProducesResponseType(typeof(IncidentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public Task<IncidentDto> Close(Guid id, [FromServices] ChangeIncident useCase, CancellationToken cancellationToken) =>
        ChangeAsync(id, new CloseIncident(), useCase, cancellationToken);

    /// <summary>
    /// Change priority and category (support, while open). Both deadlines are recalculated from the report time under
    /// the policy that applies, which can make the incident overdue at once.
    /// </summary>
    [HttpPost("{id:guid}/triage")]
    [Authorize(Roles = IncidentAccess.Support)]
    [ProducesResponseType(typeof(IncidentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public Task<IncidentDto> Triage(Guid id, [FromBody] TriageIncidentDto dto, [FromServices] ChangeIncident useCase, CancellationToken cancellationToken) =>
        ChangeAsync(id, new TriageIncident(dto.Priority!.Value, dto.CategoryId, dto.Note), useCase, cancellationToken);

    /// <summary>Add a comment: anyone who can see the incident, until it's closed. No If-Match (append-only).</summary>
    [HttpPost("{id:guid}/comments")]
    [ProducesResponseType(typeof(IncidentCommentDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<IncidentCommentDto>> AddComment(Guid id, [FromBody] AddIncidentCommentDto dto,
        [FromServices] CommentOnIncident useCase, CancellationToken cancellationToken)
    {
        var comment = await useCase.HandleAsync(id, dto.Body, cancellationToken);
        var name = await people.ForAsync([comment.AuthorId], cancellationToken);
        return CreatedAtAction(nameof(Comments), new { id },
            new IncidentCommentDto(comment.Id, comment.AuthorId, comment.Body, comment.CreatedAtUtc) { AuthorName = name(comment.AuthorId) });
    }

    /// <summary>The incident's comments, oldest first.</summary>
    [HttpGet("{id:guid}/comments")]
    [ProducesResponseType(typeof(IReadOnlyList<IncidentCommentDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<IncidentCommentDto>>> Comments(Guid id, CancellationToken cancellationToken)
    {
        if (!await (await Visible(cancellationToken)).AnyAsync(x => x.Id == id, cancellationToken))
            return NotFound();

        var comments = await db.IncidentComments.AsNoTracking().Where(x => x.IncidentId == id)
            .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Select(x => new IncidentCommentDto(x.Id, x.AuthorId, x.Body, x.CreatedAtUtc))
            .ToListAsync(cancellationToken);
        var name = await people.ForAsync(comments.Select(c => (Guid?)c.AuthorId), cancellationToken);
        return comments.Select(c => c with { AuthorName = name(c.AuthorId) }).ToList();
    }

    /// <summary>Who the incident was assigned to, and by whom, oldest first.</summary>
    [HttpGet("{id:guid}/assignments")]
    [ProducesResponseType(typeof(IReadOnlyList<IncidentAssignmentChangeDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<IncidentAssignmentChangeDto>>> Assignments(Guid id, CancellationToken cancellationToken)
    {
        if (!await (await Visible(cancellationToken)).AnyAsync(x => x.Id == id, cancellationToken))
            return NotFound();

        var changes = await db.IncidentAssignmentHistory.AsNoTracking().Where(x => x.IncidentId == id)
            .OrderBy(x => x.OccurredAtUtc).ThenBy(x => x.Id)
            .Select(x => new IncidentAssignmentChangeDto(x.PreviousAssigneeId, x.NewAssigneeId, x.ActorId, x.OccurredAtUtc))
            .ToListAsync(cancellationToken);
        var name = await people.ForAsync(changes.SelectMany(c => new[] { c.PreviousAssigneeId, c.NewAssigneeId, c.ActorId }), cancellationToken);
        return changes.Select(c => c with
        {
            PreviousAssigneeName = name(c.PreviousAssigneeId), NewAssigneeName = name(c.NewAssigneeId), ActorName = name(c.ActorId),
        }).ToList();
    }

    /// <summary>
    /// Runs one command, then answers with the incident as it is now and its new ETag. The caller can still see it:
    /// they could before, and no command takes visibility away (support sees all; reporters stay reporters).
    /// </summary>
    private async Task<IncidentDto> ChangeAsync(Guid id, IncidentCommand command, ChangeIncident useCase, CancellationToken cancellationToken)
    {
        await useCase.HandleAsync(id, command, Request.RequiredIfMatch(), cancellationToken);
        var dto = await Project((await Visible(cancellationToken)).Where(x => x.Id == id)).SingleAsync(cancellationToken);
        Response.SetETag(dto.ETag);
        return await NamedAsync(dto, cancellationToken);
    }

    // ---------- Names (P3-3 decision 1a): one directory call per response, after the query ----------

    private async Task<IncidentDto> NamedAsync(IncidentDto dto, CancellationToken cancellationToken) =>
        (await NamedAsync([dto], cancellationToken))[0];

    private async Task<PagedResult<IncidentDto>> NamedAsync(PagedResult<IncidentDto> page, CancellationToken cancellationToken) =>
        page with { Items = await NamedAsync(page.Items, cancellationToken) };

    private async Task<IReadOnlyList<IncidentDto>> NamedAsync(IReadOnlyList<IncidentDto> items, CancellationToken cancellationToken)
    {
        var name = await people.ForAsync(items.SelectMany(i => new[] { (Guid?)i.ReportedBy, i.AssigneeId }), cancellationToken);
        return items.Select(i => i with { ReportedByName = name(i.ReportedBy), AssigneeName = name(i.AssigneeId) }).ToList();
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
            EntityTag.Format(EF.Property<byte[]>(x, RowVersionExtensions.PropertyName)))
        {
            SourceModule = x.SourceModule,
            SourceReference = x.SourceReference,
        });
    }
}

/// <summary>Who may work on incidents (ADR-017 decision 5): support agents and admins.</summary>
internal static class IncidentAccess
{
    public const string Support = $"{Roles.Admin},{Roles.SupportAgent}";
}
