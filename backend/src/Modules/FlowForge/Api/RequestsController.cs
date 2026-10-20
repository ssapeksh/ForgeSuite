using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Http;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Contracts.Organization;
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
/// </summary>
[ApiController]
[Route("api/requests")]
public sealed class RequestsController(FlowForgeDbContext dbContext, IOptions<FlowForgeOptions> options) : ControllerBase
{
    private string Currency => options.Value.Currency;

    [HttpPost]
    [Authorize(Roles = Roles.Requester)]
    [ProducesResponseType(typeof(RequestResponseDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<RequestResponseDto>> Create(
        [FromBody] CreateRequestDto dto, [FromServices] CreateRequest useCase, CancellationToken cancellationToken)
    {
        if (!RequestTextRules.Validate(dto.Title, dto.Description, ModelState))
            return ValidationProblem(ModelState);

        var input = new RequestInput(dto.Title, dto.Description, dto.RequestTypeCode, dto.Amount, dto.Priority);
        var request = await useCase.HandleAsync(new CreateRequestCommand(input, dto.AssignmentId), cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = request.Id }, await ReadAsync(request.Id, cancellationToken));
    }

    /// <summary>Edit a draft. Only its creator; only while it's a draft. Needs If-Match (428 without, 412 when stale).</summary>
    [HttpPut("{id:guid}")]
    [Authorize(Roles = Roles.Requester)]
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

        await useCase.HandleAsync(id, new RequestInput(dto.Title, dto.Description, dto.RequestTypeCode, dto.Amount, dto.Priority),
            Request.RequiredIfMatch(), cancellationToken);
        return await ReadAsync(id, cancellationToken);
    }

    /// <summary>
    /// Submit a draft: the first matching rule picks the approval flow (or the default, one level up), and each step
    /// is routed up the organisation, skipping vacant positions and the creator (ADR-010).
    /// </summary>
    [HttpPost("{id:guid}/submit")]
    [Authorize(Roles = Roles.Requester)]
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
    /// Optional body: <c>{ "comment": "…" }</c>.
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

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(RequestResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RequestResponseDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var dto = await Project(dbContext.BusinessRequests.Where(x => x.Id == id)).SingleOrDefaultAsync(cancellationToken);
        return dto is null ? NotFound() : WithETag(dto);
    }

    /// <summary>The request's timeline, oldest first: who did what, when, and why (comments).</summary>
    [HttpGet("{id:guid}/history")]
    [ProducesResponseType(typeof(IReadOnlyList<RequestHistoryEntryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<RequestHistoryEntryDto>>> History(Guid id, CancellationToken cancellationToken)
    {
        if (!await dbContext.BusinessRequests.AnyAsync(x => x.Id == id, cancellationToken))
            return NotFound();

        return await dbContext.RequestHistory.AsNoTracking()
            .Where(x => x.BusinessRequestId == id)
            .OrderBy(x => x.OccurredAtUtc).ThenBy(x => x.Id)
            .Select(x => new RequestHistoryEntryDto(x.Action, x.FromStatus, x.ToStatus, x.StepNumber, x.ActorId, x.Comment, x.Details, x.OccurredAtUtc))
            .ToListAsync(cancellationToken);
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<RequestResponseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<RequestResponseDto>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (!Paging.IsValid(page, pageSize))
            return InvalidPaging();

        return await Project(dbContext.BusinessRequests
                .OrderByDescending(x => x.CreatedAtUtc)
                .ThenByDescending(x => x.Id))
            .ToPagedResultAsync(page, pageSize, cancellationToken);
    }

    /// <summary>Requests whose current step is waiting for a position you hold, longest-waiting first. Never your own.</summary>
    [HttpGet("awaiting-my-approval")]
    [ProducesResponseType(typeof(PagedResult<RequestResponseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<RequestResponseDto>>> AwaitingMyApproval(
        [FromServices] ICurrentUser currentUser, [FromServices] IOrganizationDirectory directory,
        [FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (!Paging.IsValid(page, pageSize))
            return InvalidPaging();

        var me = await currentUser.GetUserIdAsync(cancellationToken);
        var myPositions = (await directory.GetActiveAssignmentsAsync(me, cancellationToken)).Select(a => a.PositionId).ToList();

        return await Project(dbContext.BusinessRequests
                .Where(x => x.Status == RequestStatus.PendingApproval && x.CreatedBy != me)
                .Where(x => x.ApprovalSteps.Any(s => s.Status == ApprovalStepStatus.Pending && myPositions.Contains(s.ApproverPositionId)))
                // Submitted before Slice D: no SubmittedAtUtc, so fall back to the last change.
                .OrderBy(x => x.SubmittedAtUtc ?? x.UpdatedAtUtc)
                .ThenBy(x => x.Id))
            .ToPagedResultAsync(page, pageSize, cancellationToken);
    }

    private ActionResult InvalidPaging()
    {
        ModelState.AddModelError("pageSize", $"Page must be at least 1 and pageSize must be between 1 and {Paging.MaxPageSize}.");
        return ValidationProblem(ModelState);
    }

    /// <summary>The request as it is now, with its new ETag also in the response header.</summary>
    private async Task<RequestResponseDto> ReadAsync(Guid id, CancellationToken cancellationToken) =>
        WithETag(await Project(dbContext.BusinessRequests.Where(x => x.Id == id)).SingleAsync(cancellationToken));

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
