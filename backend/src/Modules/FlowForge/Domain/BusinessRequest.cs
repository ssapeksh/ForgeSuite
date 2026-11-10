using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.Modules.FlowForge.Domain;

public sealed class BusinessRequest
{
    /// <summary>One limit for the DTOs, the database and the tests (ISSUE-005: the docs said 200, the code said 160).</summary>
    public const int TitleMaxLength = 200;
    public const int DescriptionMaxLength = 4000;

    private readonly List<RequestApprovalStep> _approvalSteps = [];
    private readonly List<RequestHistoryEntry> _history = [];
    private readonly List<RequestLine> _lines = [];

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
        Record(RequestAction.Created, fromStatus: null, createdBy, CreatedAtUtc);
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

    /// <summary>When it entered approval; null for drafts (and for requests submitted before Slice D).</summary>
    public DateTimeOffset? SubmittedAtUtc { get; private set; }

    public IReadOnlyList<RequestApprovalStep> ApprovalSteps => _approvalSteps;

    /// <summary>What a stock request needs (ADR-008); empty for other request types.</summary>
    public IReadOnlyList<RequestLine> Lines => _lines;

    /// <summary>
    /// Entries this instance has added. The aggregate only ever appends, so commands don't load the stored timeline;
    /// the read side queries RequestHistory for the full story.
    /// </summary>
    public IReadOnlyList<RequestHistoryEntry> History => _history;

    public RequestApprovalStep? CurrentStep => _approvalSteps.SingleOrDefault(s => s.Status == ApprovalStepStatus.Pending);

    public void UpdateDraft(Guid editorId, string title, string description, RequestDetails details, TimeProvider clock)
    {
        EnsureEditableBy(editorId);

        Title = title.Trim();
        Description = description.Trim();
        Apply(details);
        UpdatedAtUtc = clock.GetUtcNow();
        Record(RequestAction.Updated, RequestStatus.Draft, editorId, UpdatedAtUtc);
    }

    /// <summary>Only the creator, only a draft (403/409). Checked before the input, so those answers come before a 400.</summary>
    public void EnsureEditableBy(Guid editorId)
    {
        EnsureCreator(editorId, "edit");
        EnsureStatus(RequestStatus.Draft, "request.not_draft", "Only draft requests can be edited.");
    }

    /// <summary>Checked before routing, so a stranger gets 403/409 rather than routing errors.</summary>
    public void EnsureSubmittableBy(Guid submitterId)
    {
        EnsureCreator(submitterId, "submit");
        EnsureStatus(RequestStatus.Draft, "request.not_draft", "Only draft requests can be submitted.");
    }

    /// <summary>
    /// A request type that needs stock can't go to approval without saying what it needs: 409 request.lines_required.
    /// Checked before routing, like <see cref="EnsureSubmittableBy"/>.
    /// </summary>
    public void EnsureLinesReady(bool requiresStock)
    {
        if (requiresStock && _lines.Count == 0)
            throw new DomainRuleViolationException("request.lines_required", "A stock request needs at least one line before it can be submitted.");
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
        SubmittedAtUtc = UpdatedAtUtc;
        Record(RequestAction.Submitted, RequestStatus.Draft, submitterId, UpdatedAtUtc,
            details: $"Routed by flow '{approvalFlowKey}' v{approvalFlowVersion}: {steps.Count} step(s).");
    }

    /// <summary>
    /// Approves the current step. <paramref name="approverPositionIds"/> are the positions the approver holds right now.
    /// The last approved step completes the request. The comment is optional.
    /// </summary>
    public void Approve(Guid approverId, IReadOnlyCollection<int> approverPositionIds, string? comment, TimeProvider clock)
    {
        var step = EnsureCanDecide(approverId, approverPositionIds, "approved");
        var text = DecisionComment.Normalize(comment, required: false);
        var now = clock.GetUtcNow();
        step.Decide(ApprovalStepStatus.Approved, approverId, now, text);

        var next = _approvalSteps.Where(s => s.Status == ApprovalStepStatus.Waiting).MinBy(s => s.StepNumber);
        if (next is null)
            Status = RequestStatus.Approved;
        else
            next.Activate();

        UpdatedAtUtc = now;
        Record(next is null ? RequestAction.Approved : RequestAction.StepApproved, RequestStatus.PendingApproval, approverId, now,
            step.StepNumber, text);
    }

    /// <summary>Rejects at the current step; steps that never ran become Skipped. A comment is required: say why.</summary>
    public void Reject(Guid approverId, IReadOnlyCollection<int> approverPositionIds, string? comment, TimeProvider clock)
    {
        // Who and when first (403/409), then the comment (400): rejecting a draft still says "not pending".
        var step = EnsureCanDecide(approverId, approverPositionIds, "rejected");
        var text = DecisionComment.Normalize(comment, required: true);
        var now = clock.GetUtcNow();
        step.Decide(ApprovalStepStatus.Rejected, approverId, now, text);
        foreach (var waiting in _approvalSteps.Where(s => s.Status == ApprovalStepStatus.Waiting))
            waiting.Skip();

        Status = RequestStatus.Rejected;
        UpdatedAtUtc = now;
        Record(RequestAction.Rejected, RequestStatus.PendingApproval, approverId, now, step.StepNumber, text);
    }

    /// <summary>
    /// The final approval held the stock (ADR-008): each line gets the reservation that holds it, and the Approved entry
    /// says so. Every line must be held; a partial answer is a bug in the caller, not a business outcome.
    /// </summary>
    public void RecordReservations(IReadOnlyDictionary<int, Guid> reservationByLine)
    {
        EnsureStatus(RequestStatus.Approved, "request.not_approved", "Only an approved request holds stock.");
        if (reservationByLine.Count != _lines.Count || _lines.Any(l => !reservationByLine.ContainsKey(l.LineNumber)))
            throw new ArgumentException("Every line needs exactly one reservation.", nameof(reservationByLine));

        foreach (var line in _lines)
            line.HeldBy(reservationByLine[line.LineNumber]);
        NewEntry(RequestAction.Approved).AddDetails($"Stock reserved for {_lines.Count} line(s).");
    }

    /// <summary>A rejection gave back stock held by an earlier attempt to approve (ADR-008); said only when there was some.</summary>
    public void RecordReleasedHolds(int released)
    {
        EnsureStatus(RequestStatus.Rejected, "request.not_rejected", "Only a rejected request gives its stock back.");
        if (released > 0)
            NewEntry(RequestAction.Rejected).AddDetails($"Released {released} stock hold(s) left by an earlier approval attempt.");
    }

    private RequestHistoryEntry NewEntry(RequestAction action) =>
        _history.LastOrDefault(e => e.Action == action)
        ?? throw new InvalidOperationException($"No new {action} entry: record the decision first.");

    // ToStatus is always the state after the change, so it can't be passed wrongly.
    private void Record(RequestAction action, RequestStatus? fromStatus, Guid actorId, DateTimeOffset at,
        int? stepNumber = null, string? comment = null, string? details = null) =>
        _history.Add(new RequestHistoryEntry(action, fromStatus, Status, actorId, at, stepNumber, comment, details));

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
        var lines = details.Lines ?? [];
        RequestLine.Validate(lines, details.RequiresStock);

        RequestTypeId = details.RequestTypeId;
        Amount = details.Amount;
        Priority = details.Priority;

        // Replaced as a whole: the requester sends the full list each time (removed lines are deleted with the save).
        _lines.Clear();
        _lines.AddRange(lines.Select((line, i) => new RequestLine(i + 1, line)));
    }

    private void Apply(RaisedFrom? raisedFrom)
    {
        RaisedFromAssignmentId = raisedFrom?.AssignmentId;
        DepartmentId = raisedFrom?.DepartmentId;
    }
}
