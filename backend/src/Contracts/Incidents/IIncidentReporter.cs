namespace ForgeSuite.Contracts.Incidents;

/// <summary>
/// Reporting a problem another module ran into (ADR-008): FlowForge reports a stock shortage that blocks an approval.
/// One open incident per source: a second report while it's open (not Closed) adds a comment instead of a new incident.
/// </summary>
public interface IIncidentReporter
{
    Task<IncidentReportResult> ReportForSourceAsync(IncidentReport report, CancellationToken cancellationToken = default);
}

/// <summary>
/// What happened and to which record: <paramref name="SourceType"/> (e.g. "flowforge.request", at most 32 characters) and
/// <paramref name="SourceId"/> say where; <paramref name="CategoryCode"/> is an IncidentHub category (e.g. "INV").
/// <paramref name="Description"/> becomes the new incident's description, or the comment on the open one.
/// </summary>
public sealed record IncidentReport(
    string SourceType, Guid SourceId, string CategoryCode, ReportedPriority Priority, string Title, string Description, Guid ReporterId);

/// <summary>How urgent, in words every module understands; IncidentHub maps it to P1…P4.</summary>
public enum ReportedPriority
{
    Critical,
    High,
    Medium,
    Low,
}

/// <summary>The incident the report went to; <paramref name="Created"/> is false when it was added to an open one.</summary>
public sealed record IncidentReportResult(Guid IncidentId, string Number, bool Created);
