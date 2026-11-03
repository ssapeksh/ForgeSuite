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
}
