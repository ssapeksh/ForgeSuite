using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.IncidentHub.Domain;

namespace ForgeSuite.Modules.IncidentHub.Application;

/// <summary>
/// Who is looking (ADR-017 decision 4a): their user id and their incident roles from the token. Support agents and
/// admins see every incident.
/// </summary>
public sealed record IncidentViewer(Guid UserId, bool IsSupport, bool IsAdmin)
{
    public bool SeesEverything => IsSupport || IsAdmin;

    /// <summary>The same person as the domain sees an actor.</summary>
    public IncidentActor ToActor() => new(UserId, IsSupport, IsAdmin);
}

/// <summary>
/// The one rule for which incidents someone may see, as a filter on the query (the ADR-013 pattern): the database never
/// returns, counts or pages an incident the viewer may not see. Visible to its reporter, its assignee, and every
/// SupportAgent and Admin. Everyone else gets the same 404 as for an id that doesn't exist.
/// </summary>
public static class IncidentVisibility
{
    public static IQueryable<Incident> VisibleTo(this IQueryable<Incident> incidents, IncidentViewer viewer)
    {
        if (viewer.SeesEverything)
            return incidents;

        var me = viewer.UserId;
        return incidents.Where(i => i.ReportedBy == me || i.AssigneeId == me);
    }
}

/// <summary>Builds the caller's <see cref="IncidentViewer"/> once per HTTP request (scoped).</summary>
public sealed class CurrentIncidentViewer(ICurrentUser currentUser)
{
    private IncidentViewer? _viewer;

    public async Task<IncidentViewer> GetAsync(CancellationToken cancellationToken) =>
        _viewer ??= new IncidentViewer(await currentUser.GetUserIdAsync(cancellationToken),
            currentUser.IsInRole(Roles.SupportAgent), currentUser.IsInRole(Roles.Admin));
}
