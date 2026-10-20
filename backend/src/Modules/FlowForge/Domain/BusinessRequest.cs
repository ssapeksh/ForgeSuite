using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.Modules.FlowForge.Domain;

public sealed class BusinessRequest
{
    private readonly List<RequestApprovalStep> _approvalSteps = [];

    private BusinessRequest()
    {
        Title = string.Empty;
        Description = string.Empty;
    }

    // Time comes from a TimeProvider, never DateTimeOffset.UtcNow, so tests can control the clock.
    public BusinessRequest(string title, string description, Guid createdBy, RequestDetails details, RaisedFrom? raisedFrom,
        TimeProvider clock)
    {
        Id = Guid.NewGuid();
        Title = title.Trim();
        Description = description.Trim();
        CreatedBy = createdBy;
        Status = RequestStatus.Draft;
        Apply(details);
        Apply(raisedFrom);
        CreatedAtUtc = clock.GetUtcNow();
        UpdatedAtUtc = CreatedAtUtc;
    }

    public Guid Id { get; private set; }
    public string Title { get; private set; }
    public string Description { get; private set; }
    public RequestStatus Status { get; private set; }
    public Guid CreatedBy { get; private set; }
    public int RequestTypeId { get; private set; }
    public decimal? Amount { get; private set; }
    public RequestPriority Priority { get; private set; }

    /// <summary>The creator's assignment the request was raised under (ADR-009); null until known.</summary>
    public int? RaisedFromAssignmentId { get; private set; }

    /// <summary>Snapshot of the department of <see cref="RaisedFromAssignmentId"/>.</summary>
    public int? DepartmentId { get; private set; }

    /// <summary>Which approval flow routed this request (ADR-010).</summary>
    public string? ApprovalFlowKey { get; private set; }

    /// <summary>The version of <see cref="ApprovalFlowKey"/> that routed it; later edits to the flow don't change this request.</summary>
    public int? ApprovalFlowVersion { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public IReadOnlyList<RequestApprovalStep> ApprovalSteps => _approvalSteps;

    public RequestApprovalStep? CurrentStep => _approvalSteps.SingleOrDefault(s => s.Status == ApprovalStepStatus.Pending);

    public void UpdateDraft(Guid editorId, string title, string description, RequestDetails details, TimeProvider clock)
    {
        EnsureCreator(editorId, "edit");
        EnsureStatus(RequestStatus.Draft, "request.not_draft", "Only draft requests can be edited.");

        Title = title.Trim();
        Description = description.Trim();
        Apply(details);
        UpdatedAtUtc = clock.GetUtcNow();
    }

    /// <summary>Checked before routing, so a stranger gets 403/409 rather than routing errors.</summary>
    public void EnsureSubmittableBy(Guid submitterId)
    {
        EnsureCreator(submitterId, "submit");
        EnsureStatus(RequestStatus.Draft, "request.not_draft", "Only draft requests can be submitted.");
    }

    /// <summary>Used at submit time when the request was created before the creator had an assignment.</summary>
    public void RaiseFrom(RaisedFrom raisedFrom)
    {
        EnsureStatus(RequestStatus.Draft, "request.not_draft", "Only draft requests can change where they were raised from.");
        Apply(raisedFrom);
    }

    public void Submit(Guid submitterId, string approvalFlowKey, int approvalFlowVersion, IReadOnlyList<ResolvedApprovalStep> steps,
        TimeProvider clock)
    {
        EnsureSubmittableBy(submitterId);
        if (RaisedFromAssignmentId is null)
            throw new DomainRuleViolationException("request.no_assignment", "The request isn't linked to one of your positions.");
        if (steps.Count == 0)
            throw new DomainRuleViolationException("request.no_approver", "No approver could be found for this request.");

        _approvalSteps.Clear();
        foreach (var step in steps.OrderBy(s => s.StepNumber))
            _approvalSteps.Add(new RequestApprovalStep(step, ApprovalStepStatus.Waiting));
        _approvalSteps[0].Activate();

        ApprovalFlowKey = approvalFlowKey;
        ApprovalFlowVersion = approvalFlowVersion;
        Status = RequestStatus.PendingApproval;
        UpdatedAtUtc = clock.GetUtcNow();
    }

    /// <summary>
    /// Approves the current step. <paramref name="approverPositionIds"/> are the positions the approver holds right now.
    /// The last approved step completes the request.
    /// </summary>
    public void Approve(Guid approverId, IReadOnlyCollection<int> approverPositionIds, TimeProvider clock)
    {
        var step = EnsureCanDecide(approverId, approverPositionIds, "approved");
        var now = clock.GetUtcNow();
        step.Decide(ApprovalStepStatus.Approved, approverId, now);

        var next = _approvalSteps.Where(s => s.Status == ApprovalStepStatus.Waiting).MinBy(s => s.StepNumber);
        if (next is null)
            Status = RequestStatus.Approved;
        else
            next.Activate();

        UpdatedAtUtc = now;
    }

    /// <summary>Rejects at the current step; steps that never ran become Skipped.</summary>
    public void Reject(Guid approverId, IReadOnlyCollection<int> approverPositionIds, TimeProvider clock)
    {
        var step = EnsureCanDecide(approverId, approverPositionIds, "rejected");
        var now = clock.GetUtcNow();
        step.Decide(ApprovalStepStatus.Rejected, approverId, now);
        foreach (var waiting in _approvalSteps.Where(s => s.Status == ApprovalStepStatus.Waiting))
            waiting.Skip();

        Status = RequestStatus.Rejected;
        UpdatedAtUtc = now;
    }

    private RequestApprovalStep EnsureCanDecide(Guid approverId, IReadOnlyCollection<int> approverPositionIds, string verb)
    {
        EnsureStatus(RequestStatus.PendingApproval, "request.not_pending", $"Only pending requests can be {verb}.");

        // Separation of duties is about people: holding the approver position doesn't let you decide your own request.
        if (approverId == CreatedBy)
            throw new DomainForbiddenException("request.self_approval", "You can't decide on a request you created.");

        var step = CurrentStep!;
        if (!approverPositionIds.Contains(step.ApproverPositionId))
            throw new DomainForbiddenException("request.not_approver", $"Step {step.StepNumber} ('{step.Name}') must be decided by the holder of another position.");

        return step;
    }

    private void EnsureCreator(Guid actorId, string verb)
    {
        if (actorId != CreatedBy)
            throw new DomainForbiddenException("request.not_creator", $"Only the creator can {verb} this request.");
    }

    private void EnsureStatus(RequestStatus expected, string code, string message)
    {
        if (Status != expected)
            throw new DomainRuleViolationException(code, message);
    }

    private void Apply(RequestDetails details)
    {
        RequestTypeId = details.RequestTypeId;
        Amount = details.Amount;
        Priority = details.Priority;
    }

    private void Apply(RaisedFrom? raisedFrom)
    {
        RaisedFromAssignmentId = raisedFrom?.AssignmentId;
        DepartmentId = raisedFrom?.DepartmentId;
    }
}
