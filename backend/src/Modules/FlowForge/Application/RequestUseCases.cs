using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Contracts.Organization;
using ForgeSuite.Modules.FlowForge.Application.Approvals;
using ForgeSuite.Modules.FlowForge.Domain;

namespace ForgeSuite.Modules.FlowForge.Application;

/// <summary>What the requester enters. <paramref name="Lines"/> replace the draft's lines as a whole (ADR-008).</summary>
public sealed record RequestInput(string Title, string Description, string? RequestTypeCode, decimal? Amount, RequestPriority? Priority,
    IReadOnlyList<RequestLineInput>? Lines = null);

public sealed record CreateRequestCommand(RequestInput Input, int? AssignmentId);

public sealed class CreateRequest(
    IBusinessRequestStore store, ICurrentUser currentUser, IOrganizationDirectory directory, RequestLineCatalog lineCatalog, TimeProvider clock)
{
    public async Task<BusinessRequest> HandleAsync(CreateRequestCommand command, CancellationToken cancellationToken)
    {
        var me = await currentUser.GetUserIdAsync(cancellationToken);
        var details = await store.ToDetailsAsync(command.Input, cancellationToken);
        await lineCatalog.EnsureValidAsync(details, cancellationToken);

        // Raised under the chosen assignment, or the creator's primary one. Without any, the draft can
        // still be created; submitting it will need an assignment (request.no_assignment).
        AssignmentInfo? raisedFrom = command.AssignmentId is { } assignmentId
            ? await directory.RequireOwnActiveAssignmentAsync(assignmentId, me, cancellationToken)
            : (await directory.GetActiveAssignmentsAsync(me, cancellationToken)).SingleOrDefault(a => a.IsPrimary);

        var request = new BusinessRequest(command.Input.Title, command.Input.Description, me, details,
            raisedFrom is null ? null : new RaisedFrom(raisedFrom.AssignmentId, raisedFrom.DepartmentId), clock);
        store.Add(request);
        await store.SaveChangesAsync(cancellationToken);
        return request;
    }
}

/// <summary>Edits need the caller's If-Match (ADR-004): two tabs editing one draft must not silently overwrite each other.</summary>
public sealed class UpdateDraft(IBusinessRequestStore store, CurrentRequestViewer viewer, RequestLineCatalog lineCatalog, TimeProvider clock)
{
    public async Task<BusinessRequest> HandleAsync(Guid id, RequestInput input, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        var me = await viewer.GetAsync(cancellationToken);
        var request = await store.RequireVisibleAsync(id, me, cancellationToken);
        store.EnsureVersion(request, ifMatch);

        // Who may edit (403/409) before what was entered (400), as in the rest of the state machine.
        request.EnsureEditableBy(me.UserId);
        var details = await store.ToDetailsAsync(input, cancellationToken);
        await lineCatalog.EnsureValidAsync(details, cancellationToken);
        request.UpdateDraft(me.UserId, input.Title, input.Description, details, clock);
        await store.SaveChangesAsync(cancellationToken);
        return request;
    }
}

public sealed class SubmitRequest(
    IBusinessRequestStore store, CurrentRequestViewer viewer, IOrganizationDirectory directory,
    ApprovalFlowSelector flowSelector, ApprovalRouter router, RequestLineCatalog lineCatalog, TimeProvider clock)
{
    public async Task<BusinessRequest> HandleAsync(Guid id, IfMatch? ifMatch, CancellationToken cancellationToken)
    {
        var caller = await viewer.GetAsync(cancellationToken);
        var request = await store.RequireVisibleAsync(id, caller, cancellationToken);
        store.EnsureVersion(request, ifMatch);
        var me = caller.UserId;
        request.EnsureSubmittableBy(me);

        // A stock request says what it needs, and that must still exist in the catalog (ADR-008).
        request.EnsureLinesReady((await store.GetRequestTypeAsync(request.RequestTypeId, cancellationToken)).RequiresStock);
        await lineCatalog.EnsureStillAvailableAsync(request.Lines, cancellationToken);

        AssignmentInfo raisedFrom;
        if (request.RaisedFromAssignmentId is { } assignmentId)
        {
            // The position may have changed since the draft was created; it must still be theirs.
            raisedFrom = await directory.GetAssignmentAsync(assignmentId, cancellationToken) is { IsActive: true } current && current.UserId == me
                ? current
                : throw new DomainRuleViolationException("request.assignment_inactive",
                    "The position this request was raised under is no longer yours; edit the request or ask an admin.");
        }
        else
        {
            raisedFrom = (await directory.GetActiveAssignmentsAsync(me, cancellationToken)).SingleOrDefault(a => a.IsPrimary)
                ?? throw new DomainRuleViolationException("request.no_assignment",
                    "You don't hold a position yet, so there is no one to route the approval to. Ask an admin to assign you.");
            request.RaiseFrom(new RaisedFrom(raisedFrom.AssignmentId, raisedFrom.DepartmentId));
        }

        var flow = await flowSelector.SelectAsync(request, cancellationToken);
        var steps = await router.RouteAsync(flow, new RoutingContext(me, raisedFrom), cancellationToken);

        request.Submit(me, flow.Key, flow.Version, steps, clock);
        await store.SaveChangesAsync(cancellationToken);
        return request;
    }
}

/// <summary>
/// Approve or reject. If-Match is optional here: the state machine already refuses a decided request, and two
/// decisions racing each other are caught by the request's rowversion when saving (409 concurrency.conflict).
/// </summary>
public sealed class DecideRequest(IBusinessRequestStore store, CurrentRequestViewer viewer, TimeProvider clock)
{
    public Task<BusinessRequest> ApproveAsync(Guid id, string? comment, IfMatch? ifMatch, CancellationToken cancellationToken) =>
        DecideAsync(id, ifMatch, (request, me, positions) => request.Approve(me, positions, comment, clock), cancellationToken);

    /// <summary>Reject: <paramref name="comment"/> is required (400 request.comment_required).</summary>
    public Task<BusinessRequest> RejectAsync(Guid id, string? comment, IfMatch? ifMatch, CancellationToken cancellationToken) =>
        DecideAsync(id, ifMatch, (request, me, positions) => request.Reject(me, positions, comment, clock), cancellationToken);

    private async Task<BusinessRequest> DecideAsync(
        Guid id, IfMatch? ifMatch, Action<BusinessRequest, Guid, IReadOnlyCollection<int>> decide, CancellationToken cancellationToken)
    {
        // Holders are checked now, not at submit, so a manager who started after submit can decide. The viewer's
        // positions are the ones they hold now: the same lookup decides what they may see and what they may decide.
        var me = await viewer.GetAsync(cancellationToken);
        var request = await store.RequireVisibleAsync(id, me, cancellationToken);
        store.EnsureVersion(request, ifMatch);

        decide(request, me.UserId, me.PositionIds);
        await store.SaveChangesAsync(cancellationToken);
        return request;
    }
}

internal static class RequestUseCaseExtensions
{
    /// <summary>
    /// The request, if <paramref name="viewer"/> may see it. Otherwise the same 404 as for an id that doesn't exist
    /// (ADR-013): a 403 here would confirm the request exists.
    /// </summary>
    public static async Task<BusinessRequest> RequireVisibleAsync(
        this IBusinessRequestStore store, Guid id, RequestViewer viewer, CancellationToken cancellationToken) =>
        await store.FindVisibleAsync(id, viewer, cancellationToken)
        ?? throw new DomainNotFoundException("request.not_found", $"Request {id} doesn't exist.");

    public static async Task<RequestDetails> ToDetailsAsync(this IBusinessRequestStore store, RequestInput input, CancellationToken cancellationToken)
    {
        var type = await store.RequireActiveRequestTypeAsync(
            string.IsNullOrWhiteSpace(input.RequestTypeCode) ? RequestType.GeneralCode : input.RequestTypeCode, cancellationToken);
        return new RequestDetails(type.Id, input.Amount, input.Priority ?? RequestPriority.Normal, type.RequiresStock, input.Lines ?? []);
    }

    public static async Task<RequestType> RequireActiveRequestTypeAsync(this IBusinessRequestStore store, string code, CancellationToken cancellationToken)
    {
        var normalized = code.Trim().ToUpperInvariant();
        return await store.FindActiveRequestTypeAsync(normalized, cancellationToken)
            ?? throw new DomainValidationException("request_type.unknown", $"Request type '{normalized}' doesn't exist.");
    }

    public static async Task<AssignmentInfo> RequireOwnActiveAssignmentAsync(
        this IOrganizationDirectory directory, int assignmentId, Guid userId, CancellationToken cancellationToken) =>
        await directory.GetAssignmentAsync(assignmentId, cancellationToken) is { IsActive: true } assignment && assignment.UserId == userId
            ? assignment
            // Same answer whether it doesn't exist or belongs to someone else: don't reveal other people's assignments.
            : throw new DomainForbiddenException("request.assignment_not_yours", "You can only raise requests from your own active positions.");
}
