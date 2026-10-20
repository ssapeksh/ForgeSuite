using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.FlowForge.Domain;

namespace FlowForge.UnitTests;

/// <summary>Every state change writes exactly one history entry, with the right before/after state (Slice D).</summary>
public sealed class RequestHistoryTests
{
    private static readonly Guid Alice = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid Bob = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid Erin = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
    private const int TeamLead = 20, FinanceHead = 40;

    private static readonly DateTimeOffset Start = new(2026, 10, 20, 9, 0, 0, TimeSpan.Zero);
    private static readonly RequestDetails General = new(RequestType.GeneralId, null, RequestPriority.Normal);
    private readonly FixedTimeProvider _clock = new(Start);

    private BusinessRequest Draft() => new("Servers", "Two rack servers", Alice, General, new RaisedFrom(7, 3), _clock);

    private BusinessRequest TwoStepSubmitted()
    {
        var request = Draft();
        request.Submit(Alice, "large-purchase", 2, [new(1, "Manager", TeamLead, null), new(2, "Finance", FinanceHead, null)], _clock);
        return request;
    }

    [Fact]
    public void Create_RecordsCreated_AsADraft()
    {
        var entry = Assert.Single(Draft().History);

        Assert.Equal((RequestAction.Created, (RequestStatus?)null, RequestStatus.Draft, Alice, Start),
            (entry.Action, entry.FromStatus, entry.ToStatus, entry.ActorId, entry.OccurredAtUtc));
    }

    [Fact]
    public void FullTwoStepApproval_WritesOneEntryPerChange_InOrder()
    {
        var request = Draft();
        _clock.Advance(TimeSpan.FromMinutes(5));
        request.UpdateDraft(Alice, "Servers (2U)", "Two rack servers", General, _clock);
        _clock.Advance(TimeSpan.FromMinutes(5));
        request.Submit(Alice, "large-purchase", 2, [new(1, "Manager", TeamLead, null), new(2, "Finance", FinanceHead, null)], _clock);
        _clock.Advance(TimeSpan.FromHours(1));
        request.Approve(Bob, [TeamLead], "Needed for the lab", _clock);
        _clock.Advance(TimeSpan.FromHours(1));
        request.Approve(Erin, [FinanceHead], null, _clock);

        Assert.Equal(
            [
                (RequestAction.Created, (RequestStatus?)null, RequestStatus.Draft, (int?)null, Alice),
                (RequestAction.Updated, RequestStatus.Draft, RequestStatus.Draft, null, Alice),
                (RequestAction.Submitted, RequestStatus.Draft, RequestStatus.PendingApproval, null, Alice),
                (RequestAction.StepApproved, RequestStatus.PendingApproval, RequestStatus.PendingApproval, 1, Bob),
                (RequestAction.Approved, RequestStatus.PendingApproval, RequestStatus.Approved, 2, Erin),
            ],
            request.History.Select(h => (h.Action, h.FromStatus, h.ToStatus, h.StepNumber, h.ActorId)));
        Assert.Equal("Routed by flow 'large-purchase' v2: 2 step(s).", request.History[2].Details);
        Assert.Equal("Needed for the lab", request.History[3].Comment);
        Assert.Equal(Start.AddMinutes(10), request.SubmittedAtUtc);
        Assert.Equal(Start.AddMinutes(10).AddHours(2), request.History[^1].OccurredAtUtc);
    }

    [Fact]
    public void Reject_RecordsTheComment_OnTheStepAndInTheHistory()
    {
        var request = TwoStepSubmitted();

        request.Reject(Bob, [TeamLead], "  Over the team budget  ", _clock);

        var entry = request.History[^1];
        Assert.Equal((RequestAction.Rejected, RequestStatus.PendingApproval, RequestStatus.Rejected, (int?)1, "Over the team budget"),
            (entry.Action, entry.FromStatus!.Value, entry.ToStatus, entry.StepNumber, entry.Comment));
        Assert.Equal("Over the team budget", request.ApprovalSteps[0].Comment); // trimmed
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Reject_WithoutAComment_Is400_AndChangesNothing(string? comment)
    {
        var request = TwoStepSubmitted();
        var entriesBefore = request.History.Count;

        var error = Assert.Throws<DomainValidationException>(() => request.Reject(Bob, [TeamLead], comment, _clock));

        Assert.Equal("request.comment_required", error.Code);
        Assert.Equal(RequestStatus.PendingApproval, request.Status);
        Assert.Equal(ApprovalStepStatus.Pending, request.ApprovalSteps[0].Status);
        Assert.Equal(entriesBefore, request.History.Count);
    }

    [Fact]
    public void Reject_ADraft_StillSaysNotPending_BeforeComplainingAboutTheComment()
    {
        var error = Assert.Throws<DomainRuleViolationException>(() => Draft().Reject(Bob, [TeamLead], null, _clock));

        Assert.Equal("request.not_pending", error.Code); // state (409) is checked before input (400)
    }

    [Fact]
    public void Approve_ABlankComment_IsStoredAsNone_AndOver1000CharactersIsRejected()
    {
        var request = TwoStepSubmitted();
        var tooLong = new string('x', RequestHistoryEntry.MaxTextLength + 1);

        Assert.Equal("request.comment_too_long",
            Assert.Throws<DomainValidationException>(() => request.Approve(Bob, [TeamLead], tooLong, _clock)).Code);

        request.Approve(Bob, [TeamLead], "   ", _clock);
        Assert.Null(request.History[^1].Comment);
        Assert.Null(request.ApprovalSteps[0].Comment);
    }

    [Fact]
    public void FailedActions_WriteNoHistory()
    {
        var request = TwoStepSubmitted();
        var entriesBefore = request.History.Count;

        Assert.ThrowsAny<DomainException>(() => request.Approve(Alice, [TeamLead], null, _clock));  // self-approval
        Assert.ThrowsAny<DomainException>(() => request.Approve(Erin, [FinanceHead], null, _clock)); // wrong step
        Assert.ThrowsAny<DomainException>(() => request.UpdateDraft(Alice, "x y z", "x y z", General, _clock)); // not a draft

        Assert.Equal(entriesBefore, request.History.Count);
    }
}
