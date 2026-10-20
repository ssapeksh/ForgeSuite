using ForgeSuite.Modules.FlowForge.Application;
using ForgeSuite.Modules.FlowForge.Domain;

namespace FlowForge.UnitTests;

/// <summary>
/// ADR-013's rule, run in memory over real requests (the same expression EF turns into SQL in the integration tests).
/// </summary>
public sealed class RequestVisibilityTests
{
    private static readonly Guid Alice = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"); // creator
    private static readonly Guid Bob = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");   // Team Lead, then moves away
    private static readonly Guid Dave = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");  // a peer
    private const int Engineer = 10, TeamLead = 20, Manager = 30, Architect = 25;

    private static readonly RequestDetails General = new(RequestType.GeneralId, null, RequestPriority.Normal);
    private readonly FixedTimeProvider _clock = new(new DateTimeOffset(2026, 10, 20, 9, 0, 0, TimeSpan.Zero));

    private BusinessRequest Draft() => new("Monitor", "27-inch monitor", Alice, General, new RaisedFrom(1, 1), _clock);

    private BusinessRequest TwoStep()
    {
        var request = Draft();
        request.Submit(Alice, "two-step", 1, [new(1, "Lead", TeamLead, null), new(2, "Manager", Manager, null)], _clock);
        return request;
    }

    private static bool Sees(RequestViewer viewer, BusinessRequest request) =>
        new[] { request }.AsQueryable().VisibleTo(viewer).Any();

    private static RequestViewer Viewer(Guid user, params int[] positions) => new(user, positions, SeesEverything: false);

    [Fact]
    public void TheCreator_SeesTheirDraft_NobodyElseDoes_NotEvenTheFutureApprover()
    {
        var draft = Draft();

        Assert.True(Sees(Viewer(Alice, Engineer), draft));
        Assert.False(Sees(Viewer(Bob, TeamLead), draft));
    }

    [Fact]
    public void HoldersOfAnyStepsPosition_SeeIt_WhateverTheStepsStatus()
    {
        var request = TwoStep(); // step 1 Pending, step 2 Waiting

        Assert.True(Sees(Viewer(Bob, TeamLead), request));
        Assert.True(Sees(Viewer(Guid.NewGuid(), Manager), request));
        Assert.False(Sees(Viewer(Dave, Engineer), request));
    }

    [Fact]
    public void WhoeverDecidedAStep_StillSeesIt_AfterLeavingThePosition()
    {
        var request = TwoStep();
        request.Approve(Bob, [TeamLead], null, _clock);

        Assert.True(Sees(Viewer(Bob, Architect), request)); // he holds another position now
    }

    [Fact]
    public void SomeoneWhoSeesEverything_SeesEvenADraft()
    {
        Assert.True(Sees(new RequestViewer(Dave, [], SeesEverything: true), Draft()));
    }
}
