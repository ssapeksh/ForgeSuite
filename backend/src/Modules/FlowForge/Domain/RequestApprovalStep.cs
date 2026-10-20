namespace ForgeSuite.Modules.FlowForge.Domain;

public enum ApprovalStepStatus
{
    /// <summary>Not reached yet.</summary>
    Waiting = 0,

    /// <summary>The step that has to be decided now.</summary>
    Pending = 1,

    Approved = 2,
    Rejected = 3,

    /// <summary>Never ran, because an earlier step rejected the request.</summary>
    Skipped = 4
}

/// <summary>
/// One approval step of one request, created at submit time (a snapshot). The approver is a
/// position, not a person: whoever holds it when the decision is made may decide (ADR-009/010).
/// </summary>
public sealed class RequestApprovalStep
{
    private RequestApprovalStep()
    {
        Name = string.Empty;
    }

    internal RequestApprovalStep(ResolvedApprovalStep resolved, ApprovalStepStatus status)
    {
        StepNumber = resolved.StepNumber;
        Name = resolved.Name;
        ApproverPositionId = resolved.ApproverPositionId;
        Note = resolved.Note;
        Status = status;
    }

    public int Id { get; private set; }
    public Guid BusinessRequestId { get; private set; }
    public int StepNumber { get; private set; }
    public string Name { get; private set; }
    public int ApproverPositionId { get; private set; }

    /// <summary>How the approver was found, e.g. which vacant positions were skipped.</summary>
    public string? Note { get; private set; }

    public ApprovalStepStatus Status { get; private set; }
    public Guid? DecidedBy { get; private set; }
    public DateTimeOffset? DecidedAtUtc { get; private set; }

    /// <summary>The decider's comment (required when rejecting).</summary>
    public string? Comment { get; private set; }

    internal void Activate() => Status = ApprovalStepStatus.Pending;

    internal void Decide(ApprovalStepStatus outcome, Guid decidedBy, DateTimeOffset at, string? comment)
    {
        Status = outcome;
        DecidedBy = decidedBy;
        DecidedAtUtc = at;
        Comment = comment;
    }

    internal void Skip() => Status = ApprovalStepStatus.Skipped;
}
