namespace ForgeSuite.Modules.FlowForge.Domain;

public enum RequestPriority
{
    Low = 0,
    Normal = 1,
    High = 2,
    Urgent = 3
}

/// <summary>
/// The editable business details of a request. <paramref name="RequiresStock"/> comes from the request type and
/// decides whether <paramref name="Lines"/> are allowed (ADR-008); a draft's lines are replaced as a whole.
/// </summary>
public sealed record RequestDetails(int RequestTypeId, decimal? Amount, RequestPriority Priority, bool RequiresStock = false,
    IReadOnlyList<RequestLineInput>? Lines = null);

/// <summary>Snapshot of where the request was raised from: the creator's assignment and its department (ADR-009).</summary>
public sealed record RaisedFrom(int AssignmentId, int DepartmentId);

/// <summary>An approval step as resolved at submit time (ADR-010): which position must decide it.</summary>
public sealed record ResolvedApprovalStep(int StepNumber, string Name, int ApproverPositionId, string? Note);
