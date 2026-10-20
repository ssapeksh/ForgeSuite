using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.FlowForge.Domain;

namespace FlowForge.UnitTests;

public sealed class ApprovalFlowTests
{
    private static readonly DateTimeOffset Start = new(2026, 10, 20, 9, 0, 0, TimeSpan.Zero);
    private readonly FixedTimeProvider _clock = new(Start);

    private static readonly ApprovalStepDefinition Manager = new("Manager approval", new ReportingLineRule(1));
    private static readonly ApprovalStepDefinition Finance = new("Finance approval", new FixedPositionRule(40));

    [Fact]
    public void NewFlow_IsVersion1_CurrentAndActive_WithNumberedSteps()
    {
        var flow = new ApprovalFlow("  Large-Purchase ", " Large purchases ", [Manager, Finance], _clock);

        Assert.Equal(("large-purchase", "Large purchases", 1, true, true), (flow.Key, flow.Name, flow.Version, flow.IsCurrent, flow.IsActive));
        Assert.Equal(Start, flow.CreatedAtUtc);
        Assert.Equal([(1, ApproverKind.ReportingLine), (2, ApproverKind.FixedPosition)], flow.Steps.Select(s => (s.StepNumber, s.Kind)));
        Assert.Equal(new FixedPositionRule(40), flow.Steps[1].Rule);
        Assert.False(flow.IsDefault);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("-starts-with-hyphen")]
    [InlineData("has space")]
    [InlineData("under_score")]
    public void InvalidKey_IsRejected(string key)
    {
        var error = Assert.Throws<DomainValidationException>(() => new ApprovalFlow(key, "Flow", [Manager], _clock));
        Assert.Equal("flow.key_invalid", error.Code);
    }

    [Fact]
    public void NoSteps_OrTooMany_AreRejected()
    {
        Assert.Equal("flow.no_steps", Assert.Throws<DomainValidationException>(() => new ApprovalFlow("empty", "Flow", [], _clock)).Code);

        var eleven = Enumerable.Repeat(Manager, ApprovalFlow.MaxSteps + 1).ToList();
        Assert.Equal("flow.too_many_steps", Assert.Throws<DomainValidationException>(() => new ApprovalFlow("long", "Flow", eleven, _clock)).Code);
    }

    [Theory]
    [MemberData(nameof(BadRules))]
    public void StepParametersOutOfRange_AreRejected(ApproverRule rule)
    {
        var error = Assert.Throws<DomainValidationException>(() => new ApprovalFlow("bad", "Flow", [new("Step", rule)], _clock));
        Assert.Equal("flow.step_parameters", error.Code);
    }

    public static TheoryData<ApproverRule> BadRules => [new ReportingLineRule(0), new ReportingLineRule(11), new UpToRankRule(-1), new FixedPositionRule(0)];

    [Fact]
    public void StepWithoutName_IsRejected()
    {
        var error = Assert.Throws<DomainValidationException>(() => new ApprovalFlow("noname", "Flow", [new("  ", new ReportingLineRule(1))], _clock));
        Assert.Equal("flow.step_name_invalid", error.Code);
    }

    [Fact]
    public void NextVersion_IsANewRow_AndTheOldOneIsKeptButNoLongerCurrent()
    {
        var v1 = new ApprovalFlow("purchase", "Purchases", [Manager], _clock);
        _clock.Advance(TimeSpan.FromDays(1));

        var v2 = v1.CreateNextVersion("Purchases (with finance)", [Manager, Finance], _clock);

        Assert.Equal(("purchase", 2, true, 2), (v2.Key, v2.Version, v2.IsCurrent, v2.Steps.Count));
        Assert.Equal(Start.AddDays(1), v2.CreatedAtUtc);
        Assert.False(v1.IsCurrent);
        Assert.Single(v1.Steps); // untouched: requests routed by v1 can still be explained
    }

    [Fact]
    public void OnlyTheCurrentActiveVersion_CanBeChanged()
    {
        var v1 = new ApprovalFlow("purchase", "Purchases", [Manager], _clock);
        v1.CreateNextVersion("v2", [Manager], _clock);
        Assert.Equal("flow.not_current", Assert.Throws<DomainRuleViolationException>(() => v1.CreateNextVersion("v3", [Manager], _clock)).Code);

        var other = new ApprovalFlow("other", "Other", [Manager], _clock);
        other.Deactivate(usedByActiveRules: false);
        Assert.Equal("flow.inactive", Assert.Throws<DomainRuleViolationException>(() => other.CreateNextVersion("v2", [Manager], _clock)).Code);
    }

    [Fact]
    public void Deactivate_IsRefused_ForTheDefaultFlow_AndWhileRulesUseIt()
    {
        var defaultFlow = new ApprovalFlow(ApprovalFlow.DefaultKey, "Default", [Manager], _clock);
        Assert.True(defaultFlow.IsDefault);
        Assert.Equal("flow.default_required", Assert.Throws<DomainRuleViolationException>(() => defaultFlow.Deactivate(false)).Code);

        var used = new ApprovalFlow("used", "Used", [Manager], _clock);
        Assert.Equal("flow.in_use", Assert.Throws<DomainRuleViolationException>(() => used.Deactivate(usedByActiveRules: true)).Code);

        used.Deactivate(usedByActiveRules: false);
        Assert.False(used.IsActive);
    }
}
