using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Contracts.Organization;
using ForgeSuite.Modules.FlowForge.Application.Approvals;

namespace FlowForge.UnitTests;

public sealed class ApprovalRoutingTests
{
    private static readonly Guid Alice = Guid.NewGuid();
    private static readonly Guid Bob = Guid.NewGuid();
    private static readonly Guid Carol = Guid.NewGuid();

    // Engineer(1) → TeamLead(2) → Manager(3) → Head(4)
    private const int Engineer = 1, TeamLead = 2, Manager = 3, Head = 4;

    private static readonly RoutingContext AliceAsEngineer =
        new(Alice, new AssignmentInfo(AssignmentId: 100, UserId: Alice, PositionId: Engineer, DepartmentId: 9, IsPrimary: true, IsActive: true));

    private static Task<IReadOnlyList<ForgeSuite.Modules.FlowForge.Domain.ResolvedApprovalStep>> RouteAsync(
        FakeDirectory directory, ApprovalFlow? flow = null) =>
        new ApprovalRouter([new ReportingLineResolver(directory)]).RouteAsync(flow ?? ApprovalFlows.Default, AliceAsEngineer, CancellationToken.None);

    [Fact]
    public async Task DefaultFlow_RoutesOneLevelUp()
    {
        var directory = FakeDirectory.ChainAbove(Engineer,
            (TeamLead, "Team Lead", [Bob]), (Manager, "Manager", [Carol]));

        var step = Assert.Single(await RouteAsync(directory));

        Assert.Equal((1, "Manager approval", TeamLead), (step.StepNumber, step.Name, step.ApproverPositionId));
        Assert.Null(step.Note);
    }

    [Fact]
    public async Task VacantManager_IsSkipped_AndTheNoteSaysSo()
    {
        var directory = FakeDirectory.ChainAbove(Engineer,
            (TeamLead, "Team Lead", []), (Manager, "Manager", [Carol]));

        var step = Assert.Single(await RouteAsync(directory));

        Assert.Equal(Manager, step.ApproverPositionId);
        Assert.Equal("Skipped Team Lead (vacant); routed to Manager.", step.Note);
    }

    [Fact]
    public async Task ManagerHeldOnlyByTheCreator_IsSkipped()
    {
        // Alice also holds the Team Lead position (a second assignment), so she can't approve her own request.
        var directory = FakeDirectory.ChainAbove(Engineer,
            (TeamLead, "Team Lead", [Alice]), (Manager, "Manager", [Carol]));

        var step = Assert.Single(await RouteAsync(directory));

        Assert.Equal(Manager, step.ApproverPositionId);
        Assert.Contains("held only by the requester", step.Note);
    }

    [Fact]
    public async Task ManagerSharedByTheCreatorAndSomeoneElse_IsNotSkipped()
    {
        var directory = FakeDirectory.ChainAbove(Engineer, (TeamLead, "Team Lead", [Alice, Bob]));

        var step = Assert.Single(await RouteAsync(directory));

        Assert.Equal(TeamLead, step.ApproverPositionId); // Bob can approve; the domain stops Alice
    }

    [Fact]
    public async Task NobodyAbove_HasNoApprover()
    {
        var error = await Assert.ThrowsAsync<DomainRuleViolationException>(() => RouteAsync(FakeDirectory.ChainAbove(Engineer)));
        Assert.Equal("request.no_approver", error.Code);
    }

    [Fact]
    public async Task EveryoneAboveVacant_HasNoApprover_AndExplainsWhy()
    {
        var directory = FakeDirectory.ChainAbove(Engineer, (TeamLead, "Team Lead", []), (Head, "Head", []));

        var error = await Assert.ThrowsAsync<DomainRuleViolationException>(() => RouteAsync(directory));

        Assert.Equal("request.no_approver", error.Code);
        Assert.Contains("Team Lead (vacant), Head (vacant)", error.Message);
    }

    [Fact]
    public async Task TwoLevelsUp_StartsAtTheSecondPosition()
    {
        var directory = FakeDirectory.ChainAbove(Engineer,
            (TeamLead, "Team Lead", [Bob]), (Manager, "Manager", [Carol]));
        var flow = new ApprovalFlow("skip-level", [new ApprovalFlowStep("Skip-level approval", new ReportingLineRule(2))]);

        var step = Assert.Single(await RouteAsync(directory, flow));

        Assert.Equal(Manager, step.ApproverPositionId);
    }

    [Fact]
    public async Task MultiStepFlow_NumbersTheStepsInOrder()
    {
        var directory = FakeDirectory.ChainAbove(Engineer, (TeamLead, "Team Lead", [Bob]), (Manager, "Manager", [Carol]));
        var flow = new ApprovalFlow("two-step",
            [new ApprovalFlowStep("Lead", new ReportingLineRule(1)), new ApprovalFlowStep("Manager", new ReportingLineRule(2))]);

        var steps = await RouteAsync(directory, flow);

        Assert.Equal([(1, TeamLead), (2, Manager)], steps.Select(s => (s.StepNumber, s.ApproverPositionId)));
    }

    /// <summary>An in-memory IOrganizationDirectory: only the reporting chain matters for routing.</summary>
    private sealed class FakeDirectory(int from, IReadOnlyList<PositionInChain> chain) : IOrganizationDirectory
    {
        public static FakeDirectory ChainAbove(int from, params (int Id, string Title, Guid[] Holders)[] chain) =>
            new(from, chain.Select((p, i) => new PositionInChain(p.Id, p.Title, Rank: 10 * (i + 2), DepartmentId: 9, p.Holders)).ToList());

        public Task<IReadOnlyList<PositionInChain>> GetReportingChainAsync(int positionId, CancellationToken cancellationToken = default) =>
            Task.FromResult(positionId == from ? chain : (IReadOnlyList<PositionInChain>)[]);

        public Task<IReadOnlyList<AssignmentInfo>> GetActiveAssignmentsAsync(Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<AssignmentInfo?> GetAssignmentAsync(int assignmentId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Guid>> GetActiveHoldersAsync(int positionId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<int>> GetDepartmentAncestryAsync(int departmentId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
