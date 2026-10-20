using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.FlowForge.Domain;

namespace FlowForge.UnitTests;

public sealed class BusinessRequestTests
{
    private static readonly Guid Alice = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"); // creator
    private static readonly Guid Bob = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");   // holds TeamLead
    private static readonly Guid Erin = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");  // holds Finance

    private const int TeamLead = 20;
    private const int FinanceHead = 40;

    private static readonly DateTimeOffset Start = new(2026, 10, 19, 9, 0, 0, TimeSpan.Zero);
    private static readonly RequestDetails General = new(RequestType.GeneralId, null, RequestPriority.Normal);

    private readonly FixedTimeProvider _clock = new(Start);

    private BusinessRequest NewDraft() =>
        new("Materials request", "Request materials for a prototype.", Alice, General, new RaisedFrom(7, 3), _clock);

    private BusinessRequest Submitted(params ResolvedApprovalStep[] steps)
    {
        var request = NewDraft();
        request.Submit(Alice, "test", 1, steps.Length > 0 ? steps : [new(1, "Manager approval", TeamLead, null)], _clock);
        return request;
    }

    [Fact]
    public void NewRequest_StartsAsDraft_WithItsDetailsAndRaisedFromSnapshot()
    {
        var request = new BusinessRequest("Laptop", "Developer laptop", Alice,
            new RequestDetails(2, 1500.50m, RequestPriority.High), new RaisedFrom(7, 3), _clock);

        Assert.Equal(RequestStatus.Draft, request.Status);
        Assert.Equal(Alice, request.CreatedBy);
        Assert.Equal((2, 1500.50m, RequestPriority.High), (request.RequestTypeId, request.Amount, request.Priority));
        Assert.Equal((7, 3), (request.RaisedFromAssignmentId!.Value, request.DepartmentId!.Value));
        Assert.Equal(Start, request.CreatedAtUtc);
        Assert.Empty(request.ApprovalSteps);
    }

    [Fact]
    public void UpdateDraft_ByTheCreator_ChangesDetailsAndUpdatedAtUtc()
    {
        var request = NewDraft();
        _clock.Advance(TimeSpan.FromHours(1));

        request.UpdateDraft(Alice, "New title", "New description", new RequestDetails(2, 99m, RequestPriority.Urgent), _clock);

        Assert.Equal("New title", request.Title);
        Assert.Equal(RequestPriority.Urgent, request.Priority);
        Assert.Equal(Start.AddHours(1), request.UpdatedAtUtc);
        Assert.Equal(Start, request.CreatedAtUtc);
    }

    [Fact]
    public void UpdateDraft_BySomeoneElse_IsForbidden()
    {
        var error = Assert.Throws<DomainForbiddenException>(() => NewDraft().UpdateDraft(Bob, "x y z", "x y z", General, _clock));
        Assert.Equal("request.not_creator", error.Code);
    }

    [Fact]
    public void UpdateDraft_AfterSubmit_IsAConflict()
    {
        var error = Assert.Throws<DomainRuleViolationException>(() => Submitted().UpdateDraft(Alice, "x y z", "x y z", General, _clock));
        Assert.Equal("request.not_draft", error.Code);
    }

    [Fact]
    public void Submit_CreatesTheSteps_FirstPendingRestWaiting()
    {
        var request = Submitted(new(1, "Manager", TeamLead, null), new(2, "Finance", FinanceHead, null));

        Assert.Equal(RequestStatus.PendingApproval, request.Status);
        Assert.Equal(("test", 1), (request.ApprovalFlowKey, request.ApprovalFlowVersion!.Value));
        Assert.Collection(request.ApprovalSteps,
            s => Assert.Equal((1, ApprovalStepStatus.Pending), (s.StepNumber, s.Status)),
            s => Assert.Equal((2, ApprovalStepStatus.Waiting), (s.StepNumber, s.Status)));
    }

    [Fact]
    public void Submit_BySomeoneElse_IsForbidden()
    {
        var error = Assert.Throws<DomainForbiddenException>(() => NewDraft().Submit(Bob, "test", 1, [new(1, "M", TeamLead, null)], _clock));
        Assert.Equal("request.not_creator", error.Code);
    }

    [Fact]
    public void Submit_WithoutRaisedFrom_NeedsAnAssignment()
    {
        var request = new BusinessRequest("Laptop", "Developer laptop", Alice, General, raisedFrom: null, _clock);

        var error = Assert.Throws<DomainRuleViolationException>(() => request.Submit(Alice, "test", 1, [new(1, "M", TeamLead, null)], _clock));
        Assert.Equal("request.no_assignment", error.Code);
    }

    [Fact]
    public void Submit_WithNoSteps_HasNoApprover()
    {
        var error = Assert.Throws<DomainRuleViolationException>(() => NewDraft().Submit(Alice, "test", 1, [], _clock));
        Assert.Equal("request.no_approver", error.Code);
    }

    [Fact]
    public void Approve_ByAHolderOfTheStepPosition_OfTheLastStep_ApprovesTheRequest()
    {
        var request = Submitted();
        _clock.Advance(TimeSpan.FromHours(3));

        request.Approve(Bob, [TeamLead], null, _clock);

        Assert.Equal(RequestStatus.Approved, request.Status);
        var step = Assert.Single(request.ApprovalSteps);
        Assert.Equal((ApprovalStepStatus.Approved, Bob, Start.AddHours(3)), (step.Status, step.DecidedBy!.Value, step.DecidedAtUtc!.Value));
    }

    [Fact]
    public void Approve_AStepThatIsNotTheLast_MovesToTheNextStep()
    {
        var request = Submitted(new(1, "Manager", TeamLead, null), new(2, "Finance", FinanceHead, null));

        request.Approve(Bob, [TeamLead], null, _clock);

        Assert.Equal(RequestStatus.PendingApproval, request.Status);
        Assert.Equal(2, request.CurrentStep!.StepNumber);

        var wrongPerson = Assert.Throws<DomainForbiddenException>(() => request.Approve(Bob, [TeamLead], null, _clock));
        Assert.Equal("request.not_approver", wrongPerson.Code); // step 2 needs the Finance position

        request.Approve(Erin, [FinanceHead], null, _clock);
        Assert.Equal(RequestStatus.Approved, request.Status);
    }

    [Fact]
    public void Approve_ByTheCreator_IsForbidden_EvenIfTheyHoldTheApproverPosition()
    {
        var request = Submitted();

        var error = Assert.Throws<DomainForbiddenException>(() => request.Approve(Alice, [TeamLead], null, _clock));

        Assert.Equal("request.self_approval", error.Code);
        Assert.Equal(RequestStatus.PendingApproval, request.Status);
    }

    [Fact]
    public void Approve_BySomeoneWithoutTheStepPosition_IsForbidden()
    {
        var error = Assert.Throws<DomainForbiddenException>(() => Submitted().Approve(Erin, [FinanceHead], null, _clock));
        Assert.Equal("request.not_approver", error.Code);
    }

    [Fact]
    public void Approve_ADraft_IsAConflict()
    {
        var error = Assert.Throws<DomainRuleViolationException>(() => NewDraft().Approve(Bob, [TeamLead], null, _clock));
        Assert.Equal("request.not_pending", error.Code);
    }

    [Fact]
    public void Approve_AnAlreadyApprovedRequest_IsAConflict()
    {
        var request = Submitted();
        request.Approve(Bob, [TeamLead], null, _clock);

        var error = Assert.Throws<DomainRuleViolationException>(() => request.Approve(Bob, [TeamLead], null, _clock));
        Assert.Equal("request.not_pending", error.Code);
    }

    [Fact]
    public void Reject_AtTheFirstStep_RejectsTheRequest_AndSkipsTheRest()
    {
        var request = Submitted(new(1, "Manager", TeamLead, null), new(2, "Finance", FinanceHead, null));

        request.Reject(Bob, [TeamLead], "Over budget", _clock);

        Assert.Equal(RequestStatus.Rejected, request.Status);
        Assert.Collection(request.ApprovalSteps,
            s => Assert.Equal((ApprovalStepStatus.Rejected, Bob), (s.Status, s.DecidedBy!.Value)),
            s => Assert.Equal(ApprovalStepStatus.Skipped, s.Status));
        Assert.Null(request.CurrentStep);
    }

    [Fact]
    public void Reject_ByTheCreator_IsForbidden()
    {
        var error = Assert.Throws<DomainForbiddenException>(() => Submitted().Reject(Alice, [TeamLead], "Over budget", _clock));
        Assert.Equal("request.self_approval", error.Code);
    }
}
