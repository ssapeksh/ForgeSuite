using System.Globalization;
using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Contracts.Inventory;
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
/// Approve or reject. If-Match is optional here: the state machine already refuses a decided request. Decisions on one
/// request run one after the other (an update lock on its row), and the row version still catches anything else.
/// <para>
/// Stock requests (ADR-008): the FINAL approval holds every line through StockPilot's contract BEFORE the approval is
/// saved; a shortage is 409 request.stock_unavailable and nothing changes. A rejection gives back holds left by an
/// earlier approval attempt that crashed before saving, also before it's saved. Each order leaves, after a crash, a
/// pending request that its next decision settles.
/// </para>
/// </summary>
public sealed class DecideRequest(IBusinessRequestStore store, CurrentRequestViewer viewer, IStockReservations reservations, TimeProvider clock)
{
    /// <summary>How FlowForge names its requests to StockPilot (the reservation's source type).</summary>
    public const string StockSourceType = "flowforge.request";

    public Task<BusinessRequest> ApproveAsync(Guid id, string? comment, IfMatch? ifMatch, CancellationToken cancellationToken) =>
        DecideAsync(id, ifMatch, async (request, me, positions) =>
        {
            request.Approve(me, positions, comment, clock);
            if (request.Status == RequestStatus.Approved && await RequiresStockAsync(request, cancellationToken))
                await ReserveAsync(request, me, cancellationToken);
        }, cancellationToken);

    /// <summary>Reject: <paramref name="comment"/> is required (400 request.comment_required).</summary>
    public Task<BusinessRequest> RejectAsync(Guid id, string? comment, IfMatch? ifMatch, CancellationToken cancellationToken) =>
        DecideAsync(id, ifMatch, async (request, me, positions) =>
        {
            // Who, when and why first: only a rejection that is allowed may give stock back.
            request.Reject(me, positions, comment, clock);
            if (await RequiresStockAsync(request, cancellationToken))
                request.RecordReleasedHolds(await reservations.ReleaseForSourceAsync(Source(request), me, cancellationToken));
        }, cancellationToken);

    private async Task<BusinessRequest> DecideAsync(
        Guid id, IfMatch? ifMatch, Func<BusinessRequest, Guid, IReadOnlyCollection<int>, Task> decide, CancellationToken cancellationToken)
    {
        // Holders are checked now, not at submit, so a manager who started after submit can decide. The viewer's
        // positions are the ones they hold now: the same lookup decides what they may see and what they may decide.
        var me = await viewer.GetAsync(cancellationToken);
        return await store.InDecisionAsync(id, async () =>
        {
            var request = await store.RequireVisibleAsync(id, me, cancellationToken);
            store.EnsureVersion(request, ifMatch);

            await decide(request, me.UserId, me.PositionIds);
            await store.SaveChangesAsync(cancellationToken);
            return request;
        }, cancellationToken);
    }

    private async Task<bool> RequiresStockAsync(BusinessRequest request, CancellationToken cancellationToken) =>
        (await store.GetRequestTypeAsync(request.RequestTypeId, cancellationToken)).RequiresStock;

    private async Task ReserveAsync(BusinessRequest request, Guid approverId, CancellationToken cancellationToken)
    {
        var lines = request.Lines.OrderBy(l => l.LineNumber)
            .Select(l => new StockLineRequest(l.LineNumber, l.ProductId, l.WarehouseId, l.Quantity)).ToList();
        var result = await reservations.ReserveForSourceAsync(Source(request), lines, approverId, cancellationToken);
        if (!result.Succeeded)
            throw StockUnavailable(result.Shortages);

        request.RecordReservations(result.Reserved.ToDictionary(r => r.LineNumber, r => r.ReservationId));
    }

    private static StockSource Source(BusinessRequest request) => new(StockSourceType, request.Id, $"FlowForge request {request.Id}");

    /// <summary>409 with every line that couldn't be held, so the approver (and later the screen) can say exactly what's missing.</summary>
    private static DomainRuleViolationException StockUnavailable(IReadOnlyList<StockShortage> shortages)
    {
        static string Format(decimal q) => q.ToString("0.###", CultureInfo.InvariantCulture);
        var summary = string.Join("; ", shortages.Select(s => s.Reason == ShortageReason.Short
            ? $"line {s.LineNumber}: {s.Sku} at {s.WarehouseCode}, {Format(s.Available)} of {Format(s.Requested)} available"
            : $"line {s.LineNumber}: {s.Sku ?? s.ProductId.ToString()} at {s.WarehouseCode ?? s.WarehouseId.ToString()} can't be reserved"));
        return new DomainRuleViolationException("request.stock_unavailable",
            $"Not enough stock to approve this request, so it stays pending and nothing was reserved ({summary}).")
        {
            Extensions = new Dictionary<string, object?>
            {
                ["shortages"] = shortages.Select(s => new StockShortageInfo(s.LineNumber, s.ProductId, s.Sku, s.WarehouseId, s.WarehouseCode,
                    s.Requested, s.Available, s.Reason == ShortageReason.Short ? "short" : "unavailable")).ToList(),
            },
        };
    }
}

/// <summary>One entry of a 409 request.stock_unavailable's "shortages" (ADR-008). Reason: "short" or "unavailable".</summary>
public sealed record StockShortageInfo(
    int LineNumber, Guid ProductId, string? Sku, Guid WarehouseId, string? WarehouseCode, decimal Requested, decimal Available, string Reason);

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
