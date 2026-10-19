using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.Core.Domain;

namespace Core.UnitTests;

public sealed class PositionTests
{
    private readonly Department _it = new Department("IT", "IT", null).WithId(1);
    private readonly Position _head;
    private readonly Position _manager;
    private readonly Position _lead;

    public PositionTests()
    {
        // Head(10) ← Manager(20) ← Lead(30)
        _head = new Position(_it, "Head of IT", 40, null).WithId(10);
        _manager = new Position(_it, "IT Manager", 30, _head).WithId(20);
        _lead = new Position(_it, "Team Lead", 20, _manager).WithId(30);
    }

    [Fact]
    public void New_ReportsToTheGivenManager()
    {
        Assert.Equal(10, _manager.ReportsToPositionId);
        Assert.Equal(1, _lead.DepartmentId);
    }

    [Fact]
    public void ReportTo_Itself_IsACycle()
    {
        var error = Assert.Throws<DomainRuleViolationException>(() => _manager.ReportTo(_manager, [10]));
        Assert.Equal("position.cycle", error.Code);
    }

    [Fact]
    public void ReportTo_ASubordinate_IsACycle()
    {
        // Head reporting to Lead: Lead's chain upwards is [Manager, Head], which contains Head.
        var error = Assert.Throws<DomainRuleViolationException>(() => _head.ReportTo(_lead, [20, 10]));
        Assert.Equal("position.cycle", error.Code);
    }

    [Fact]
    public void ReportTo_Nobody_MakesItTheTopOfTheChain()
    {
        _lead.ReportTo(null, []);
        Assert.Null(_lead.ReportsToPositionId);
    }

    [Fact]
    public void ReportTo_AnInactivePosition_IsRejected()
    {
        var retired = new Position(_it, "Retired", 5, null).WithId(99);
        retired.Deactivate(hasActiveHolders: false, hasActiveReports: false);

        var error = Assert.Throws<DomainRuleViolationException>(() => _lead.ReportTo(retired, []));
        Assert.Equal("position.manager_inactive", error.Code);
    }

    [Fact]
    public void New_InAnInactiveDepartment_IsRejected()
    {
        var closed = new Department("CLOSED", "Closed", null).WithId(2);
        closed.Deactivate(hasActiveChildren: false, hasActivePositions: false);

        var error = Assert.Throws<DomainRuleViolationException>(() => new Position(closed, "Clerk", 1, null));
        Assert.Equal("position.department_inactive", error.Code);
    }

    [Theory]
    [InlineData(true, false, "position.has_holders")]
    [InlineData(false, true, "position.has_reports")]
    public void Deactivate_WhileInUse_IsRejected(bool holders, bool reports, string code)
    {
        var error = Assert.Throws<DomainRuleViolationException>(() => _manager.Deactivate(holders, reports));
        Assert.Equal(code, error.Code);
    }
}
