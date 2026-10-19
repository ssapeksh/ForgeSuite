namespace ForgeSuite.Modules.FlowForge.Domain;

public enum RequestPriority
{
    Low = 0,
    Normal = 1,
    High = 2,
    Urgent = 3
}

/// <summary>The editable business details of a request.</summary>
public sealed record RequestDetails(int RequestTypeId, decimal? Amount, RequestPriority Priority);

/// <summary>Snapshot of where the request was raised from: the creator's assignment and its department (ADR-009).</summary>
public sealed record RaisedFrom(int AssignmentId, int DepartmentId);

/// <summary>An approval step as resolved at submit time (ADR-010): which position must decide it.</summary>
public sealed record ResolvedApprovalStep(int StepNumber, string Name, int ApproverPositionId, string? Note);
