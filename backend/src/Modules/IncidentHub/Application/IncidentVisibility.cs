using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Contracts.Organization;
using ForgeSuite.Modules.IncidentHub.Domain;

namespace ForgeSuite.Modules.IncidentHub.Application;

/// <summary>
/// Who is looking (ADR-017 decision 4a, extended in §7): their user id, their incident roles from the token, and the
/// positions they hold now (escalations are routed to positions). Support agents and admins see every incident.
/// </summary>
public sealed record IncidentViewer(Guid UserId, bool IsSupport, bool IsAdmin, IReadOnlyCollection<int> PositionIds)
{
    public bool SeesEverything => IsSupport || IsAdmin;

    /// <summary>The same person as the domain sees an actor.</summary>
    public IncidentActor ToActor() => new(UserId, IsSupport, IsAdmin);
}

/// <summary>
/// The one rule for which incidents someone may see, as a filter on the query (the ADR-013 pattern): the database never
/// returns, counts or pages an incident the viewer may not see. Visible to its reporter, its assignee, the holders of a
/// position it was escalated to (P3-2), and every SupportAgent and Admin. Everyone else gets the same 404 as for an id
/// that doesn't exist.
/// </summary>
public static class IncidentVisibility
{
    public static IQueryable<Incident> VisibleTo(this IQueryable<Incident> incidents, IncidentViewer viewer)
    {
        if (viewer.SeesEverything)
            return incidents;

        // Plain locals: EF turns them into SQL parameters (and the list into a parameterised IN / JSON list).
        var me = viewer.UserId;
        var myPositions = viewer.PositionIds.ToList();
        return incidents.Where(i => i.ReportedBy == me || i.AssigneeId == me
            || i.Escalations.Any(e => e.TargetPositionId != null && myPositions.Contains(e.TargetPositionId.Value)));
    }

    /// <summary>Incidents escalated to a position <paramref name="viewer"/> holds now.</summary>
    public static IQueryable<Incident> EscalatedTo(this IQueryable<Incident> incidents, IncidentViewer viewer)
    {
        var myPositions = viewer.PositionIds.ToList();
        return incidents.Where(i => i.Escalations.Any(e => e.TargetPositionId != null && myPositions.Contains(e.TargetPositionId.Value)));
    }
}

/// <summary>Builds the caller's <see cref="IncidentViewer"/> once per HTTP request (scoped): one positions lookup.</summary>
public sealed class CurrentIncidentViewer(ICurrentUser currentUser, IOrganizationDirectory directory)
{
    private IncidentViewer? _viewer;

    public async Task<IncidentViewer> GetAsync(CancellationToken cancellationToken)
    {
        if (_viewer is not null)
            return _viewer;

        var me = await currentUser.GetUserIdAsync(cancellationToken);
        var positions = (await directory.GetActiveAssignmentsAsync(me, cancellationToken)).Select(a => a.PositionId).ToHashSet();
        return _viewer = new IncidentViewer(me, currentUser.IsInRole(Roles.SupportAgent), currentUser.IsInRole(Roles.Admin), positions);
    }
}
