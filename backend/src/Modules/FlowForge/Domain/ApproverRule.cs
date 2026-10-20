namespace ForgeSuite.Modules.FlowForge.Domain;

/// <summary>The kinds of approval step (ADR-010). Stored as text in ApprovalFlowSteps.Kind.</summary>
public enum ApproverKind
{
    /// <summary>N positions up the requester's reporting line.</summary>
    ReportingLine = 0,

    /// <summary>The nearest position up the requester's reporting line with at least a given rank.</summary>
    UpToRank = 1,

    /// <summary>One named position, wherever it sits in the organisation.</summary>
    FixedPosition = 2
}

/// <summary>How a step finds its approver position. Each kind has its own resolver in the Application layer (Strategy).</summary>
public abstract record ApproverRule
{
    public abstract ApproverKind Kind { get; }
}

/// <summary>N levels up the reporting chain from the position the request was raised under.</summary>
public sealed record ReportingLineRule(int LevelsUp) : ApproverRule
{
    public const int MaxLevelsUp = 10;

    public override ApproverKind Kind => ApproverKind.ReportingLine;
}

/// <summary>The nearest position above the requester whose rank is at least <see cref="MinRank"/>.</summary>
public sealed record UpToRankRule(int MinRank) : ApproverRule
{
    public override ApproverKind Kind => ApproverKind.UpToRank;
}

/// <summary>A specific position, e.g. "Head of Finance".</summary>
public sealed record FixedPositionRule(int PositionId) : ApproverRule
{
    public override ApproverKind Kind => ApproverKind.FixedPosition;
}

/// <summary>One step of a flow as an admin defines it: a name and how to find the approver.</summary>
public sealed record ApprovalStepDefinition(string Name, ApproverRule Rule);
