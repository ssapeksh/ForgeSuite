namespace ForgeSuite.Modules.FlowForge.Application.Approvals;

/// <summary>An ordered list of approval steps (ADR-010). B1 has only the code-defined default; B2 stores flows in tables.</summary>
public sealed record ApprovalFlow(string Key, IReadOnlyList<ApprovalFlowStep> Steps);

public sealed record ApprovalFlowStep(string Name, ApproverRule Rule);

/// <summary>How a step finds its approver position. Each kind has its own <see cref="IApproverResolver"/> (Strategy).</summary>
public abstract record ApproverRule;

/// <summary>N levels up the reporting chain from the position the request was raised under.</summary>
public sealed record ReportingLineRule(int LevelsUp) : ApproverRule;

public static class ApprovalFlows
{
    /// <summary>The company default (scope decision 2026-10-19): one step, the creator's manager position.</summary>
    public static ApprovalFlow Default { get; } = new("default", [new ApprovalFlowStep("Manager approval", new ReportingLineRule(1))]);
}
