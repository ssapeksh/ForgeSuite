using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Contracts.Organization;
using ForgeSuite.Modules.FlowForge.Application.Approvals;
using ForgeSuite.Modules.FlowForge.Domain;

namespace FlowForge.UnitTests;

public sealed class ApprovalRoutingTests
{
    private static readonly Guid Alice = Guid.NewGuid();
    private static readonly Guid Bob = Guid.NewGuid();
    private static readonly Guid Carol = Guid.NewGuid();
    private static readonly Guid Dave = Guid.NewGuid();
    private static readonly Guid Erin = Guid.NewGuid();

    // IT:      Engineer(10) → TeamLead(20) → Manager(30) → Head(40)
    // Finance: FinanceHead(40) → Cfo(50)
    private const int Engineer = 1, TeamLead = 2, Manager = 3, Head = 4, FinanceHead = 5, Cfo = 6;

    private static readonly RoutingContext AliceAsEngineer =
        new(Alice, new AssignmentInfo(AssignmentId: 100, UserId: Alice, PositionId: Engineer, DepartmentId: 9, IsPrimary: true, IsActive: true));

    private static readonly FixedTimeProvider Clock = new(new DateTimeOffset(2026, 10, 20, 9, 0, 0, TimeSpan.Zero));

    private static ApprovalFlow Flow(params (string Name, ApproverRule Rule)[] steps) =>
        new("test", "Test flow", steps.Select(s => new ApprovalStepDefinition(s.Name, s.Rule)).ToList(), Clock);

    private static readonly ApprovalFlow ManagerApproval = Flow(("Manager approval", new ReportingLineRule(1)));

    private static Task<IReadOnlyList<ResolvedApprovalStep>> RouteAsync(FakeDirectory directory, ApprovalFlow? flow = null) =>
        new ApprovalRouter([new ReportingLineResolver(directory), new UpToRankResolver(directory), new FixedPositionResolver(directory)])
            .RouteAsync(flow ?? ManagerApproval, AliceAsEngineer, CancellationToken.None);

    /// <summary>Everyone in place: Bob (Team Lead), Carol (Manager), Dave (Head), Erin (Finance Head); the CFO seat is vacant.</summary>
    private static FakeDirectory FullOrg() => new FakeDirectory()
        .Position(Engineer, "Engineer", 10, reportsTo: TeamLead, Alice)
        .Position(TeamLead, "Team Lead", 20, reportsTo: Manager, Bob)
        .Position(Manager, "Manager", 30, reportsTo: Head, Carol)
        .Position(Head, "Head", 40, reportsTo: null, Dave)
        .Position(FinanceHead, "Finance Head", 40, reportsTo: Cfo, Erin)
        .Position(Cfo, "CFO", 50, reportsTo: null);

    // --- ReportingLine -------------------------------------------------------------------------------------

    [Fact]
    public async Task ManagerApproval_RoutesOneLevelUp()
    {
        var step = Assert.Single(await RouteAsync(FullOrg()));

        Assert.Equal((1, "Manager approval", TeamLead), (step.StepNumber, step.Name, step.ApproverPositionId));
        Assert.Null(step.Note);
    }

    [Fact]
    public async Task VacantManager_IsSkipped_AndTheNoteSaysSo()
    {
        var step = Assert.Single(await RouteAsync(FullOrg().Vacate(TeamLead)));

        Assert.Equal(Manager, step.ApproverPositionId);
        Assert.Equal("Skipped Team Lead (vacant); routed to Manager.", step.Note);
    }

    [Fact]
    public async Task ManagerHeldOnlyByTheCreator_IsSkipped()
    {
        // Alice also holds the Team Lead position (a second assignment), so she can't approve her own request.
        var step = Assert.Single(await RouteAsync(FullOrg().Hold(TeamLead, Alice)));

        Assert.Equal(Manager, step.ApproverPositionId);
        Assert.Contains("held only by the requester", step.Note);
    }

    [Fact]
    public async Task ManagerSharedByTheCreatorAndSomeoneElse_IsNotSkipped()
    {
        var step = Assert.Single(await RouteAsync(FullOrg().Hold(TeamLead, Alice, Bob)));

        Assert.Equal(TeamLead, step.ApproverPositionId); // Bob can approve; the domain stops Alice
    }

    [Fact]
    public async Task NobodyAbove_HasNoApprover()
    {
        var directory = new FakeDirectory().Position(Engineer, "Engineer", 10, reportsTo: null, Alice);

        var error = await Assert.ThrowsAsync<DomainRuleViolationException>(() => RouteAsync(directory));

        Assert.Equal("request.no_approver", error.Code);
    }

    [Fact]
    public async Task EveryoneAboveVacant_HasNoApprover_AndExplainsWhy()
    {
        var directory = FullOrg().Vacate(TeamLead).Vacate(Manager).Vacate(Head);

        var error = await Assert.ThrowsAsync<DomainRuleViolationException>(() => RouteAsync(directory));

        Assert.Equal("request.no_approver", error.Code);
        Assert.Contains("Team Lead (vacant), Manager (vacant), Head (vacant)", error.Message);
    }

    [Fact]
    public async Task TwoLevelsUp_StartsAtTheSecondPosition()
    {
        var step = Assert.Single(await RouteAsync(FullOrg(), Flow(("Skip-level approval", new ReportingLineRule(2)))));

        Assert.Equal(Manager, step.ApproverPositionId);
    }

    [Fact]
    public async Task MultiStepFlow_NumbersTheStepsInOrder()
    {
        var flow = Flow(("Lead", new ReportingLineRule(1)), ("Manager", new ReportingLineRule(2)));

        var steps = await RouteAsync(FullOrg(), flow);

        Assert.Equal([(1, TeamLead), (2, Manager)], steps.Select(s => (s.StepNumber, s.ApproverPositionId)));
    }

    // --- UpToRank ------------------------------------------------------------------------------------------

    [Fact]
    public async Task UpToRank_RoutesToTheNearestPositionWithThatRankOrHigher()
    {
        var step = Assert.Single(await RouteAsync(FullOrg(), Flow(("Senior approval", new UpToRankRule(25)))));

        Assert.Equal(Manager, step.ApproverPositionId); // Team Lead (20) is passed over, not "skipped"
        Assert.Null(step.Note);
    }

    [Fact]
    public async Task UpToRank_VacantPositionAtTheRank_SkipsHigher()
    {
        var step = Assert.Single(await RouteAsync(FullOrg().Vacate(Manager), Flow(("Senior approval", new UpToRankRule(30)))));

        Assert.Equal(Head, step.ApproverPositionId);
        Assert.Equal("Skipped Manager (vacant); routed to Head.", step.Note);
    }

    [Fact]
    public async Task UpToRank_NothingSeniorEnough_HasNoApprover()
    {
        var error = await Assert.ThrowsAsync<DomainRuleViolationException>(() =>
            RouteAsync(FullOrg(), Flow(("Board approval", new UpToRankRule(99)))));

        Assert.Equal("request.no_approver", error.Code);
        Assert.Contains("rank 99", error.Message);
    }

    // --- FixedPosition -------------------------------------------------------------------------------------

    [Fact]
    public async Task FixedPosition_RoutesToThatPosition_OutsideTheRequestersLine()
    {
        var step = Assert.Single(await RouteAsync(FullOrg(), Flow(("Finance approval", new FixedPositionRule(FinanceHead)))));

        Assert.Equal(FinanceHead, step.ApproverPositionId);
        Assert.Null(step.Note);
    }

    [Fact]
    public async Task FixedPosition_Vacant_SkipsUpItsOwnReportingLine()
    {
        var directory = FullOrg().Vacate(FinanceHead).Hold(Cfo, Carol);

        var step = Assert.Single(await RouteAsync(directory, Flow(("Finance approval", new FixedPositionRule(FinanceHead)))));

        Assert.Equal(Cfo, step.ApproverPositionId);
        Assert.Equal("Skipped Finance Head (vacant); routed to CFO.", step.Note);
    }

    [Fact]
    public async Task FixedPosition_HeldOnlyByTheCreator_SkipsUp()
    {
        var directory = FullOrg().Hold(FinanceHead, Alice).Hold(Cfo, Carol);

        var step = Assert.Single(await RouteAsync(directory, Flow(("Finance approval", new FixedPositionRule(FinanceHead)))));

        Assert.Equal(Cfo, step.ApproverPositionId);
    }

    [Fact]
    public async Task FixedPosition_Inactive_IsTreatedAsVacant()
    {
        var directory = FullOrg().Deactivate(FinanceHead).Hold(Cfo, Carol);

        var step = Assert.Single(await RouteAsync(directory, Flow(("Finance approval", new FixedPositionRule(FinanceHead)))));

        Assert.Equal(Cfo, step.ApproverPositionId);
    }

    [Fact]
    public async Task FixedPosition_NobodyUpTheLine_HasNoApprover()
    {
        // Finance Head vacant, CFO vacant too.
        var error = await Assert.ThrowsAsync<DomainRuleViolationException>(() =>
            RouteAsync(FullOrg().Vacate(FinanceHead), Flow(("Finance approval", new FixedPositionRule(FinanceHead)))));

        Assert.Equal("request.no_approver", error.Code);
        Assert.Contains("Finance Head (vacant), CFO (vacant)", error.Message);
    }

    // --- Duplicate approvers -------------------------------------------------------------------------------

    [Fact]
    public async Task SamePositionOnTwoSteps_IsMergedIntoTheFirst()
    {
        // The requester's manager IS the Finance Head: Erin would otherwise approve twice.
        var directory = FullOrg().Position(Engineer, "Analyst", 10, reportsTo: FinanceHead, Alice);
        var flow = Flow(("Manager approval", new ReportingLineRule(1)), ("Finance approval", new FixedPositionRule(FinanceHead)));

        var step = Assert.Single(await RouteAsync(directory, flow));

        Assert.Equal((1, "Manager approval", FinanceHead), (step.StepNumber, step.Name, step.ApproverPositionId));
        Assert.Equal("Also covers 'Finance approval' (same approver position).", step.Note);
    }

    [Fact]
    public async Task MergedStep_LaterStepsAreRenumbered_AndKeepTheirOwnNotes()
    {
        var directory = FullOrg().Vacate(TeamLead);
        var flow = Flow(
            ("Manager approval", new ReportingLineRule(1)),   // Team Lead vacant → Manager
            ("Senior approval", new UpToRankRule(30)),         // Manager again → merged into step 1
            ("Finance approval", new FixedPositionRule(FinanceHead)));

        var steps = await RouteAsync(directory, flow);

        Assert.Equal([(1, Manager), (2, FinanceHead)], steps.Select(s => (s.StepNumber, s.ApproverPositionId)));
        Assert.Equal("Skipped Team Lead (vacant); routed to Manager. Also covers 'Senior approval' (same approver position).", steps[0].Note);
        Assert.Equal("Finance approval", steps[1].Name);
    }

    /// <summary>An in-memory organisation: positions with ranks, reporting lines and holders.</summary>
    private sealed class FakeDirectory : IOrganizationDirectory
    {
        private readonly Dictionary<int, (string Title, int Rank, int? ReportsTo, Guid[] Holders, bool IsActive)> _positions = [];

        public FakeDirectory Position(int id, string title, int rank, int? reportsTo, params Guid[] holders)
        {
            _positions[id] = (title, rank, reportsTo, holders, true);
            return this;
        }

        public FakeDirectory Hold(int id, params Guid[] holders)
        {
            _positions[id] = _positions[id] with { Holders = holders };
            return this;
        }

        public FakeDirectory Vacate(int id) => Hold(id);

        public FakeDirectory Deactivate(int id)
        {
            _positions[id] = _positions[id] with { IsActive = false };
            return this;
        }

        public Task<IReadOnlyList<PositionInChain>> GetReportingChainAsync(int positionId, CancellationToken cancellationToken = default)
        {
            var chain = new List<PositionInChain>();
            for (var id = _positions[positionId].ReportsTo; id is { } current; id = _positions[current].ReportsTo)
            {
                var p = _positions[current];
                chain.Add(new PositionInChain(current, p.Title, p.Rank, DepartmentId: 9, p.IsActive ? p.Holders : []));
            }

            return Task.FromResult<IReadOnlyList<PositionInChain>>(chain);
        }

        public Task<PositionInfo?> GetPositionAsync(int positionId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_positions.TryGetValue(positionId, out var p)
                ? new PositionInfo(positionId, p.Title, p.Rank, DepartmentId: 9, p.IsActive)
                : null);

        public Task<IReadOnlyList<Guid>> GetActiveHoldersAsync(int positionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Guid>>(_positions[positionId].Holders);

        public Task<IReadOnlyList<AssignmentInfo>> GetActiveAssignmentsAsync(Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<AssignmentInfo?> GetAssignmentAsync(int assignmentId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<int>> GetDepartmentAncestryAsync(int departmentId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<DepartmentInfo?> GetDepartmentAsync(int departmentId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<DepartmentInfo?> GetDepartmentByCodeAsync(string code, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<MemberInfo>> GetActiveMembersAsync(int departmentId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IReadOnlyCollection<Guid> userIds,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
