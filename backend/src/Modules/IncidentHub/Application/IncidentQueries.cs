using System.Linq.Expressions;
using ForgeSuite.Modules.IncidentHub.Domain;

namespace ForgeSuite.Modules.IncidentHub.Application;

public static class IncidentQueries
{
    /// <summary>
    /// <see cref="Incident.IsOpen"/> as a query filter: still somebody's job (not Resolved, not Closed). The SLA queues
    /// below are built on it, so "open" means the same thing in the list's <c>open</c> filter, the Dashboard and the queues (P6-3).
    /// </summary>
    public static Expression<Func<Incident, bool>> Open() =>
        x => x.Status != IncidentStatus.Resolved && x.Status != IncidentStatus.Closed;

    /// <summary>
    /// <see cref="Incident.IsOverdueAt"/> as a query filter, so SQL Server does the filtering (and the counting for
    /// paging). A null deadline compares as false in SQL as in C#: an incident without an SLA is never overdue.
    /// </summary>
    public static Expression<Func<Incident, bool>> OverdueAt(DateTimeOffset now) => Open().And(MissedAt(now));

    /// <summary>
    /// Open, not yet overdue, and a deadline it still has to meet falls in [<paramref name="now"/>, <paramref name="until"/>]:
    /// the unmet response deadline, or the resolution deadline (P3-2).
    /// </summary>
    public static Expression<Func<Incident, bool>> ApproachingAt(DateTimeOffset now, DateTimeOffset until) =>
        Open().And(MissedAt(now).Not()).And(x =>
            (x.FirstRespondedAtUtc == null && x.ResponseDueAtUtc >= now && x.ResponseDueAtUtc <= until)
            || (x.ResolutionDueAtUtc >= now && x.ResolutionDueAtUtc <= until));

    /// <summary>The next deadline that still matters: the response deadline until there's a response, then the resolution one.</summary>
    public static Expression<Func<Incident, DateTimeOffset?>> NextDeadline() =>
        x => x.FirstRespondedAtUtc == null && x.ResponseDueAtUtc != null ? x.ResponseDueAtUtc : x.ResolutionDueAtUtc;

    /// <summary>A deadline has passed that wasn't met: the response one (no response yet) or the resolution one.</summary>
    private static Expression<Func<Incident, bool>> MissedAt(DateTimeOffset now) =>
        x => (x.FirstRespondedAtUtc == null && x.ResponseDueAtUtc < now) || x.ResolutionDueAtUtc < now;

    // Expression trees can't call each other the way methods can: EF would see an opaque Invoke it can't translate.
    // These splice one lambda's body into the other's, with the same parameter, so the result is still plain SQL.
    private static Expression<Func<T, bool>> And<T>(this Expression<Func<T, bool>> left, Expression<Func<T, bool>> right) =>
        Expression.Lambda<Func<T, bool>>(
            Expression.AndAlso(left.Body, new ReplaceParameter(right.Parameters[0], left.Parameters[0]).Visit(right.Body)), left.Parameters);

    private static Expression<Func<T, bool>> Not<T>(this Expression<Func<T, bool>> condition) =>
        Expression.Lambda<Func<T, bool>>(Expression.Not(condition.Body), condition.Parameters);

    private sealed class ReplaceParameter(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}
