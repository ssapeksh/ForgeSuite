using ForgeSuite.Modules.FlowForge.Domain;

namespace FlowForge.UnitTests;

public sealed class BusinessRequestTests
{
    private static readonly Guid ActorId =
        Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    private static readonly DateTimeOffset Start = new(2026, 10, 19, 9, 0, 0, TimeSpan.Zero);

    private readonly FixedTimeProvider _clock = new(Start);

    private BusinessRequest NewDraft() =>
        new("Materials request", "Request materials for a prototype.", ActorId, _clock);

    [Fact]
    public void NewRequest_StartsAsDraft()
    {
        var request = NewDraft();
        Assert.Equal(RequestStatus.Draft, request.Status);
        Assert.NotEqual(Guid.Empty, request.Id);
        Assert.Equal(ActorId, request.CreatedBy);
    }

    [Fact]
    public void NewRequest_TakesItsTimestampsFromTheClock()
    {
        var request = NewDraft();
        Assert.Equal(Start, request.CreatedAtUtc);
        Assert.Equal(Start, request.UpdatedAtUtc);
    }

    [Fact]
    public void Draft_CanBeSubmitted()
    {
        var request = NewDraft();
        request.Submit(_clock);
        Assert.Equal(RequestStatus.PendingApproval, request.Status);
    }

    [Fact]
    public void Transition_UpdatesUpdatedAtUtc_AndKeepsCreatedAtUtc()
    {
        var request = NewDraft();
        _clock.Advance(TimeSpan.FromHours(2));

        request.Submit(_clock);

        Assert.Equal(Start, request.CreatedAtUtc);
        Assert.Equal(Start.AddHours(2), request.UpdatedAtUtc);
    }

    [Fact]
    public void ApprovedRequest_CannotBeSubmittedAgain()
    {
        var request = NewDraft();
        request.Submit(_clock);
        request.Approve(_clock);
        Assert.Throws<InvalidOperationException>(() => request.Submit(_clock));
    }

    [Fact]
    public void Draft_CannotBeApprovedBeforeSubmission()
    {
        var request = NewDraft();
        Assert.Throws<InvalidOperationException>(() => request.Approve(_clock));
    }

    [Fact]
    public void NonDraftRequest_CannotBeEdited()
    {
        var request = NewDraft();
        request.Submit(_clock);
        Assert.Throws<InvalidOperationException>(() =>
            request.UpdateDraft("Updated title", "Updated description.", _clock));
    }
}
