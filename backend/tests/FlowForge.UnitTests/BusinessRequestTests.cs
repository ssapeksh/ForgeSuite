using ForgeSuite.Modules.FlowForge.Domain;

namespace FlowForge.UnitTests;

public sealed class BusinessRequestTests
{
    private static readonly Guid ActorId =
        Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    [Fact]
    public void NewRequest_StartsAsDraft()
    {
        var request = new BusinessRequest("Materials request", "Request materials for a prototype.", ActorId);
        Assert.Equal(RequestStatus.Draft, request.Status);
        Assert.NotEqual(Guid.Empty, request.Id);
        Assert.Equal(ActorId, request.CreatedBy);
    }

    [Fact]
    public void Draft_CanBeSubmitted()
    {
        var request = new BusinessRequest("Materials request", "Request materials for a prototype.", ActorId);
        request.Submit();
        Assert.Equal(RequestStatus.PendingApproval, request.Status);
    }

    [Fact]
    public void ApprovedRequest_CannotBeSubmittedAgain()
    {
        var request = new BusinessRequest("Materials request", "Request materials for a prototype.", ActorId);
        request.Submit();
        request.Approve();
        Assert.Throws<InvalidOperationException>(() => request.Submit());
    }

    [Fact]
    public void Draft_CannotBeApprovedBeforeSubmission()
    {
        var request = new BusinessRequest("Materials request", "Request materials for a prototype.", ActorId);
        Assert.Throws<InvalidOperationException>(() => request.Approve());
    }

    [Fact]
    public void NonDraftRequest_CannotBeEdited()
    {
        var request = new BusinessRequest("Materials request", "Request materials for a prototype.", ActorId);
        request.Submit();
        Assert.Throws<InvalidOperationException>(() =>
            request.UpdateDraft("Updated title", "Updated description."));
    }
}
