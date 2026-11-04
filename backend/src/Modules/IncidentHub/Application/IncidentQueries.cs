using System.Linq.Expressions;
using ForgeSuite.Modules.IncidentHub.Domain;

namespace ForgeSuite.Modules.IncidentHub.Application;

public static class IncidentQueries
{
    /// <summary>
    /// <see cref="Incident.IsOverdueAt"/> as a query filter, so SQL Server does the filtering (and the counting for
    /// paging). A null deadline compares as false in SQL as in C#: an incident without an SLA is never overdue.
    /// </summary>
    public static Expression<Func<Incident, bool>> OverdueAt(DateTimeOffset now) =>
        x => x.Status != IncidentStatus.Resolved && x.Status != IncidentStatus.Closed
             && ((x.FirstRespondedAtUtc == null && x.ResponseDueAtUtc < now) || x.ResolutionDueAtUtc < now);

    /// <summary>
    /// Open, not yet overdue, and a deadline it still has to meet falls in [<paramref name="now"/>, <paramref name="until"/>]:
    /// the unmet response deadline, or the resolution deadline (P3-2).
    /// </summary>
    public static Expression<Func<Incident, bool>> ApproachingAt(DateTimeOffset now, DateTimeOffset until) =>
        x => x.Status != IncidentStatus.Resolved && x.Status != IncidentStatus.Closed
             && !((x.FirstRespondedAtUtc == null && x.ResponseDueAtUtc < now) || x.ResolutionDueAtUtc < now)
             && ((x.FirstRespondedAtUtc == null && x.ResponseDueAtUtc >= now && x.ResponseDueAtUtc <= until)
                 || (x.ResolutionDueAtUtc >= now && x.ResolutionDueAtUtc <= until));

    /// <summary>The next deadline that still matters: the response deadline until there's a response, then the resolution one.</summary>
    public static Expression<Func<Incident, DateTimeOffset?>> NextDeadline() =>
        x => x.FirstRespondedAtUtc == null && x.ResponseDueAtUtc != null ? x.ResponseDueAtUtc : x.ResolutionDueAtUtc;
}
