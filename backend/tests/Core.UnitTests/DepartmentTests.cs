using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.Core.Domain;

namespace Core.UnitTests;

public sealed class DepartmentTests
{
    // IT(1) → Infra(2) → Network(3)
    private readonly Department _it = new Department("it", "Information Technology", null).WithId(1);
    private readonly Department _infra;
    private readonly Department _network;

    public DepartmentTests()
    {
        _infra = new Department("IT-INFRA", "Infrastructure", _it).WithId(2);
        _network = new Department("IT-NET", "Network", _infra).WithId(3);
    }

    [Fact]
    public void New_NormalisesCodeAndPointsAtParent()
    {
        Assert.Equal("IT", _it.Code);
        Assert.Null(_it.ParentDepartmentId);
        Assert.Equal(1, _infra.ParentDepartmentId);
        Assert.True(_network.IsActive);
    }

    [Fact]
    public void MoveTo_UnderItself_IsACycle()
    {
        var error = Assert.Throws<DomainRuleViolationException>(() => _infra.MoveTo(_infra, []));
        Assert.Equal("department.cycle", error.Code);
    }

    [Fact]
    public void MoveTo_UnderItsOwnDescendant_IsACycle()
    {
        // Moving IT under Network: Network's ancestors are [Infra, IT], which contain IT.
        var error = Assert.Throws<DomainRuleViolationException>(() => _it.MoveTo(_network, [2, 1]));
        Assert.Equal("department.cycle", error.Code);
    }

    [Fact]
    public void MoveTo_ASibling_IsAllowed()
    {
        var finance = new Department("FIN", "Finance", null).WithId(4);

        _network.MoveTo(finance, []);

        Assert.Equal(4, _network.ParentDepartmentId);
    }

    [Fact]
    public void MoveTo_TopLevel_ClearsTheParent()
    {
        _infra.MoveTo(null, []);
        Assert.Null(_infra.ParentDepartmentId);
    }

    [Fact]
    public void MoveTo_UnderAnInactiveDepartment_IsRejected()
    {
        var old = new Department("OLD", "Old", null).WithId(9);
        old.Deactivate(hasActiveChildren: false, hasActivePositions: false);

        var error = Assert.Throws<DomainRuleViolationException>(() => _network.MoveTo(old, []));
        Assert.Equal("department.parent_inactive", error.Code);
    }

    [Theory]
    [InlineData(true, false, "department.has_active_children")]
    [InlineData(false, true, "department.has_active_positions")]
    public void Deactivate_WithActiveContent_IsRejected(bool children, bool positions, string code)
    {
        var error = Assert.Throws<DomainRuleViolationException>(() => _infra.Deactivate(children, positions));
        Assert.Equal(code, error.Code);
        Assert.True(_infra.IsActive);
    }
}
