using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Contracts.Organization;
using ForgeSuite.Modules.FlowForge.Domain;

namespace ForgeSuite.Modules.FlowForge.Application;

/// <summary>
/// Who is looking (ADR-013): their user id, the positions they hold now, and whether they see everything (Admin).
/// </summary>
public sealed record RequestViewer(Guid UserId, IReadOnlyCollection<int> PositionIds, bool SeesEverything);

/// <summary>
/// The one rule for which requests someone may see (ADR-013, closes ISSUE-013). It is a filter on the query, so the
/// database never returns, counts or pages a request the viewer may not see. A request is visible to:
/// <list type="number">
/// <item>its creator (drafts have no steps, so only the creator sees them);</item>
/// <item>the current holders of any position one of its steps is routed to, whatever that step's status;</item>
/// <item>whoever decided one of its steps, even after they moved to another position;</item>
/// <item>Admins (everything).</item>
/// </list>
/// Everyone else gets the same 404 as for an id that doesn't exist.
/// </summary>
public static class RequestVisibility
{
    public static IQueryable<BusinessRequest> VisibleTo(this IQueryable<BusinessRequest> requests, RequestViewer viewer)
    {
        if (viewer.SeesEverything)
            return requests;

        // Plain locals: EF turns them into SQL parameters (and the list into a parameterised IN / JSON list).
        var me = viewer.UserId;
        var myPositions = viewer.PositionIds.ToList();
        return requests.Where(r => r.CreatedBy == me
            || r.ApprovalSteps.Any(s => myPositions.Contains(s.ApproverPositionId) || s.DecidedBy == me));
    }
}

/// <summary>
/// Builds the caller's <see cref="RequestViewer"/> once per HTTP request (scoped): one positions lookup, shared by the
/// read endpoints and the use cases.
/// </summary>
public sealed class CurrentRequestViewer(ICurrentUser currentUser, IOrganizationDirectory directory)
{
    private RequestViewer? _viewer;

    public async Task<RequestViewer> GetAsync(CancellationToken cancellationToken)
    {
        if (_viewer is not null)
            return _viewer;

        var me = await currentUser.GetUserIdAsync(cancellationToken);
        var positions = (await directory.GetActiveAssignmentsAsync(me, cancellationToken)).Select(a => a.PositionId).ToHashSet();
        return _viewer = new RequestViewer(me, positions, currentUser.IsInRole(Roles.Admin));
    }
}
