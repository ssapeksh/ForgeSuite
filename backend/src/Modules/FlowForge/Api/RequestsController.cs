using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Http;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Contracts.Inventory;
using ForgeSuite.Modules.FlowForge.Api.Contracts;
using ForgeSuite.Modules.FlowForge.Application;
using ForgeSuite.Modules.FlowForge.Domain;
using ForgeSuite.Modules.FlowForge.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ForgeSuite.Modules.FlowForge.Api;

/// <summary>
/// Thin HTTP layer: commands go through the Application use cases (domain rules → 403/404/409 ProblemDetails);
/// reads are direct read-only projections ("CQRS-lite"). Single-request responses carry an ETag; PUT needs it back in
/// If-Match, the actions accept it (ADR-004).
/// Every read starts from <see cref="Visible"/> (ADR-013): a request the caller may not see is never listed or
/// counted, and reading it answers 404 exactly like an id that doesn't exist.
/// </summary>
[ApiController]
[Route("api/requests")]
public sealed class RequestsController(
    FlowForgeDbContext dbContext, IOptions<FlowForgeOptions> options, CurrentRequestViewer viewer, RequestNames names)
    : ControllerBase
{
    private string Currency => options.Value.Currency;

    /// <summary>The requests the caller may see; the starting point of every read below.</summary>
    /// <summary>Who may raise, edit and submit requests: requesters, and admins (Admin holds every role's permissions, 2026-11-15).</summary>
    private const string Raisers = $"{Roles.Requester},{Roles.Admin}";

    private async Task<IQueryable<BusinessRequest>> Visible(CancellationToken cancellationToken) =>
        dbContext.BusinessRequests.VisibleTo(await viewer.GetAsync(cancellationToken));

    [HttpPost]
    [Authorize(Roles = Raisers)]
    [ProducesResponseType(typeof(RequestResponseDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<RequestResponseDto>> Create(
        [FromBody] CreateRequestDto dto, [FromServices] CreateRequest useCase, CancellationToken cancellationToken)
    {
        if (!RequestTextRules.Validate(dto.Title, dto.Description, ModelState))
            return ValidationProblem(ModelState);

        var input = new RequestInput(dto.Title, dto.Description, dto.RequestTypeCode, dto.Amount, dto.Priority, ToLines(dto.Lines));
        var request = await useCase.HandleAsync(new CreateRequestCommand(input, dto.AssignmentId), cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = request.Id }, await ReadAsync(request.Id, cancellationToken));
    }

    /// <summary>Edit a draft. Only its creator; only while it's a draft. Needs If-Match (428 without, 412 when stale).</summary>
    [HttpPut("{id:guid}")]
    [Authorize(Roles = Raisers)]
    [ProducesResponseType(typeof(RequestResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<RequestResponseDto>> Update(
        Guid id, [FromBody] UpdateRequestDto dto, [FromServices] UpdateDraft useCase, CancellationToken cancellationToken)
    {
        if (!RequestTextRules.Validate(dto.Title, dto.Description, ModelState))
            return ValidationProblem(ModelState);

        await useCase.HandleAsync(id,
            new RequestInput(dto.Title, dto.Description, dto.RequestTypeCode, dto.Amount, dto.Priority, ToLines(dto.Lines)),
            Request.RequiredIfMatch(), cancellationToken);
        return await ReadAsync(id, cancellationToken);
    }

    /// <summary>
    /// Submit a draft: the first matching rule picks the approval flow (or the default, one level up), and each step
    /// is routed up the organisation, skipping vacant positions and the creator (ADR-010).
    /// </summary>
    [HttpPost("{id:guid}/submit")]
    [Authorize(Roles = Raisers)]
    [ProducesResponseType(typeof(RequestResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    public async Task<RequestResponseDto> Submit(Guid id, [FromServices] SubmitRequest useCase, CancellationToken cancellationToken)
    {
        await useCase.HandleAsync(id, Request.OptionalIfMatch(), cancellationToken);
        return await ReadAsync(id, cancellationToken);
    }

    /// <summary>
    /// Approve the current step. Allowed for current holders of the step's position, never for the creator.
    /// Optional body: <c>{ "comment": "…" }</c>. The final approval of a stock request holds every line's stock first
    /// (ADR-008): when any line can't be held, 409 <c>request.stock_unavailable</c> with <c>shortages</c>, and the request
    /// stays pending with nothing held.
    /// </summary>
    [HttpPost("{id:guid}/approve")]
    [ProducesResponseType(typeof(RequestResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    public async Task<RequestResponseDto> Approve(
        Guid id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] DecisionDto? dto, [FromServices] DecideRequest useCase,
        CancellationToken cancellationToken)
    {
        await useCase.ApproveAsync(id, dto?.Comment, Request.OptionalIfMatch(), cancellationToken);
        return await ReadAsync(id, cancellationToken);
    }

    /// <summary>
    /// Reject at the current step; later steps are marked Skipped. Body <c>{ "comment": "…" }</c> is required
    /// (400 request.comment_required). An empty body reaches the domain, so the answer carries that code.
    /// </summary>
    [HttpPost("{id:guid}/reject")]
    [ProducesResponseType(typeof(RequestResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<RequestResponseDto> Reject(
        Guid id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] DecisionDto? dto, [FromServices] DecideRequest useCase,
        CancellationToken cancellationToken)
    {
        await useCase.RejectAsync(id, dto?.Comment, Request.OptionalIfMatch(), cancellationToken);
        return await ReadAsync(id, cancellationToken);
    }

    /// <summary>One request, if you may see it (ADR-013); otherwise 404, as if it didn't exist.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(RequestResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RequestResponseDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var dto = await Project((await Visible(cancellationToken)).Where(x => x.Id == id)).SingleOrDefaultAsync(cancellationToken);
        return dto is null ? NotFound() : WithETag(await NamedAsync(dto, cancellationToken));
    }

    /// <summary>The request's timeline, oldest first: who did what, when, and why (comments). Same visibility as the request.</summary>
    [HttpGet("{id:guid}/history")]
    [ProducesResponseType(typeof(IReadOnlyList<RequestHistoryEntryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<RequestHistoryEntryDto>>> History(Guid id, CancellationToken cancellationToken)
    {
        if (!await (await Visible(cancellationToken)).AnyAsync(x => x.Id == id, cancellationToken))
            return NotFound();

        var entries = await dbContext.RequestHistory.AsNoTracking()
            .Where(x => x.BusinessRequestId == id)
            .OrderBy(x => x.OccurredAtUtc).ThenBy(x => x.Id)
            .Select(x => new RequestHistoryEntryDto(x.Action, x.FromStatus, x.ToStatus, x.StepNumber, x.ActorId, x.Comment, x.Details, x.OccurredAtUtc))
            .ToListAsync(cancellationToken);
        var name = await names.PeopleAsync(entries.Select(e => (Guid?)e.ActorId), cancellationToken);
        return entries.Select(e => e with { ActorName = name(e.ActorId) }).ToList();
    }

    /// <summary>
    /// A stock request's lines in order, with the product and warehouse as StockPilot's catalog describes them now
    /// (ADR-008). Same visibility as the request; other request types have none.
    /// </summary>
    [HttpGet("{id:guid}/lines")]
    [ProducesResponseType(typeof(IReadOnlyList<RequestLineDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<RequestLineDto>>> Lines(
        Guid id, [FromServices] IInventoryCatalog catalog, CancellationToken cancellationToken)
    {
        if (!await (await Visible(cancellationToken)).AnyAsync(x => x.Id == id, cancellationToken))
            return NotFound();

        var lines = await dbContext.RequestLines.AsNoTracking()
            .Where(x => x.BusinessRequestId == id)
            .OrderBy(x => x.LineNumber)
            .ToListAsync(cancellationToken);
        if (lines.Count == 0)
            return Array.Empty<RequestLineDto>();

        var products = (await catalog.GetProductsAsync(lines.Select(x => x.ProductId).ToList(), cancellationToken)).ToDictionary(p => p.ProductId);
        var warehouses = (await catalog.GetWarehousesAsync(lines.Select(x => x.WarehouseId).ToList(), cancellationToken)).ToDictionary(w => w.WarehouseId);
        return lines.Select(x =>
        {
            var product = products.GetValueOrDefault(x.ProductId);
            var warehouse = warehouses.GetValueOrDefault(x.WarehouseId);
            return new RequestLineDto(x.LineNumber,
                x.ProductId, product?.Sku, product?.Name, product?.UnitCode, product?.IsActive,
                x.WarehouseId, warehouse?.Code, warehouse?.Name, warehouse?.IsActive,
                x.Quantity, x.ReservationId);
        }).ToList();
    }

    /// <summary>
    /// The requests you may see (ADR-013), newest first; <c>?createdByMe=true</c> for only your own ("My requests"),
    /// <c>?status=</c> for one status (P6-1). The counts and pages only ever include visible requests.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<RequestResponseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<RequestResponseDto>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize, [FromQuery] bool createdByMe = false,
        [FromQuery] RequestStatus? status = null, CancellationToken cancellationToken = default)
    {
        if (!Paging.IsValid(page, pageSize))
            return InvalidPaging();

        var query = await Visible(cancellationToken);
        if (createdByMe)
        {
            var me = (await viewer.GetAsync(cancellationToken)).UserId;
            query = query.Where(x => x.CreatedBy == me);
        }

        if (status is { } wanted)
            query = query.Where(x => x.Status == wanted);

        return await NamedAsync(await Project(query
                .OrderByDescending(x => x.CreatedAtUtc)
                .ThenByDescending(x => x.Id))
            .ToPagedResultAsync(page, pageSize, cancellationToken), cancellationToken);
    }

    /// <summary>Requests whose current step is waiting for a position you hold, longest-waiting first. Never your own.</summary>
    [HttpGet("awaiting-my-approval")]
    [ProducesResponseType(typeof(PagedResult<RequestResponseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<RequestResponseDto>>> AwaitingMyApproval(
        [FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (!Paging.IsValid(page, pageSize))
            return InvalidPaging();

        var caller = await viewer.GetAsync(cancellationToken);
        var me = caller.UserId;
        var myPositions = caller.PositionIds.ToList();

        // Already a subset of what the caller may see (routed to their positions); Visible keeps the rule in one place.
        return await NamedAsync(await Project((await Visible(cancellationToken))
                .Where(x => x.Status == RequestStatus.PendingApproval && x.CreatedBy != me)
                .Where(x => x.ApprovalSteps.Any(s => s.Status == ApprovalStepStatus.Pending && myPositions.Contains(s.ApproverPositionId)))
                // Submitted before Slice D: no SubmittedAtUtc, so fall back to the last change.
                .OrderBy(x => x.SubmittedAtUtc ?? x.UpdatedAtUtc)
                .ThenBy(x => x.Id))
            .ToPagedResultAsync(page, pageSize, cancellationToken), cancellationToken);
    }

    // [Required] has already refused missing values (400 with the field), so the nullable members are set here.
    private static List<RequestLineInput> ToLines(IReadOnlyList<RequestLineInputDto>? lines) =>
        lines?.Select(l => new RequestLineInput(l.ProductId!.Value, l.WarehouseId!.Value, l.Quantity!.Value)).ToList() ?? [];

    private ActionResult InvalidPaging()
    {
        ModelState.AddModelError("pageSize", $"Page must be at least 1 and pageSize must be between 1 and {Paging.MaxPageSize}.");
        return ValidationProblem(ModelState);
    }

    /// <summary>
    /// The request as it is now, with its new ETag also in the response header. Called after a successful command, when
    /// the caller can always see it (they created it, or just decided a step of it).
    /// </summary>
    private async Task<RequestResponseDto> ReadAsync(Guid id, CancellationToken cancellationToken) =>
        WithETag(await NamedAsync(await Project((await Visible(cancellationToken)).Where(x => x.Id == id)).SingleAsync(cancellationToken),
            cancellationToken));

    // ---------- Names (P6-1 decision 3a): read through Core's directory after the query, once per response ----------

    private async Task<RequestResponseDto> NamedAsync(RequestResponseDto dto, CancellationToken cancellationToken) =>
        (await NamedAsync([dto], cancellationToken))[0];

    private async Task<PagedResult<RequestResponseDto>> NamedAsync(PagedResult<RequestResponseDto> page, CancellationToken cancellationToken) =>
        page with { Items = await NamedAsync(page.Items, cancellationToken) };

    private async Task<IReadOnlyList<RequestResponseDto>> NamedAsync(IReadOnlyList<RequestResponseDto> items, CancellationToken cancellationToken)
    {
        var person = await names.PeopleAsync(items.SelectMany(r => r.ApprovalSteps.Select(s => s.DecidedBy).Append(r.CreatedBy)), cancellationToken);
        var position = await names.PositionsAsync(items.SelectMany(r => r.ApprovalSteps.Select(s => s.ApproverPositionId)), cancellationToken);
        return items.Select(r => r with
        {
            CreatedByName = person(r.CreatedBy),
            ApprovalSteps = r.ApprovalSteps
                .Select(s => s with { ApproverPositionTitle = position(s.ApproverPositionId), DecidedByName = person(s.DecidedBy) })
                .ToList(),
        }).ToList();
    }

    private RequestResponseDto WithETag(RequestResponseDto dto)
    {
        Response.SetETag(dto.ETag);
        return dto;
    }

    private IQueryable<RequestResponseDto> Project(IQueryable<BusinessRequest> query)
    {
        var currency = Currency;
        return query.AsNoTracking().Select(x => new RequestResponseDto(
            x.Id, x.Title, x.Description, x.Status,
            dbContext.RequestTypes.Where(t => t.Id == x.RequestTypeId).Select(t => t.Code).Single(),
            x.Amount, currency, x.Priority, x.CreatedBy, x.RaisedFromAssignmentId, x.DepartmentId, x.ApprovalFlowKey, x.ApprovalFlowVersion,
            x.CreatedAtUtc, x.UpdatedAtUtc, x.SubmittedAtUtc,
            x.ApprovalSteps.OrderBy(s => s.StepNumber)
                .Select(s => new ApprovalStepDto(s.StepNumber, s.Name, s.ApproverPositionId, s.Status, s.DecidedBy, s.DecidedAtUtc, s.Note, s.Comment))
                .ToList(),
            // Formatting runs client-side on the fetched rowversion (EF allows that in the final projection).
            EntityTag.Format(EF.Property<byte[]>(x, RowVersionExtensions.PropertyName))));
    }
}

/// <summary>The trimmed-text rules shared by create and update, so they can't drift apart.</summary>
internal static class RequestTextRules
{
    public static bool Validate(string? title, string? description, ModelStateDictionary modelState)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length < 3)
            modelState.AddModelError("Title", "Title must contain at least 3 non-space characters.");
        if (string.IsNullOrWhiteSpace(description) || description.Trim().Length < 3)
            modelState.AddModelError("Description", "Description must contain at least 3 non-space characters.");
        return modelState.IsValid;
    }
}
