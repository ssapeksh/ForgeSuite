using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.FlowForge.Domain;

namespace FlowForge.UnitTests;

public sealed class ApprovalFlowRuleTests
{
    private const int It = 1, Infra = 2, Finance = 3;
    private const int Purchase = 2;

    private static readonly RuleConditions Any = new(null, null, null, null, null);

    // A Normal-priority GENERAL request raised in IT-INFRA (whose parent is IT), without an amount.
    private static RoutingFacts Request(decimal? amount = null, int type = RequestType.GeneralId,
        RequestPriority priority = RequestPriority.Normal, params int[] ancestry) =>
        new(ancestry.Length > 0 ? ancestry : [Infra, It], type, amount, priority);

    private static ApprovalFlowRule Rule(RuleConditions conditions) => new("Test rule", 10, "flow", conditions);

    [Fact]
    public void RuleWithoutConditions_MatchesEverything()
    {
        Assert.True(Rule(Any).Matches(Request()));
        Assert.True(Rule(Any).Matches(Request(amount: 1m, type: Purchase, priority: RequestPriority.Urgent)));
    }

    [Fact]
    public void Department_MatchesItsWholeSubTree_ButNotOtherDepartments()
    {
        var itRule = Rule(Any with { DepartmentId = It });

        Assert.True(itRule.Matches(Request(ancestry: [It])));
        Assert.True(itRule.Matches(Request(ancestry: [Infra, It]))); // a sub-department of IT
        Assert.False(itRule.Matches(Request(ancestry: [Finance])));
        Assert.False(Rule(Any with { DepartmentId = Infra }).Matches(Request(ancestry: [It]))); // not upwards
    }

    [Fact]
    public void RequestWithoutDepartment_DoesNotMatchADepartmentRule()
    {
        Assert.False(Rule(Any with { DepartmentId = It }).Matches(new RoutingFacts([], RequestType.GeneralId, null, RequestPriority.Normal)));
    }

    [Fact]
    public void TypeAndPriority_MustBeEqual()
    {
        var urgentPurchases = Rule(Any with { RequestTypeId = Purchase, Priority = RequestPriority.Urgent });

        Assert.True(urgentPurchases.Matches(Request(type: Purchase, priority: RequestPriority.Urgent)));
        Assert.False(urgentPurchases.Matches(Request(type: Purchase, priority: RequestPriority.High)));
        Assert.False(urgentPurchases.Matches(Request(type: RequestType.GeneralId, priority: RequestPriority.Urgent)));
    }

    [Theory]
    [InlineData(49_999.99, false)]
    [InlineData(50_000, true)]      // MinAmount is inclusive
    [InlineData(199_999.99, true)]
    [InlineData(200_000, false)]    // MaxAmount is exclusive, so bands don't overlap
    public void AmountBand_IsMinInclusive_MaxExclusive(decimal amount, bool matches)
    {
        var band = Rule(Any with { MinAmount = 50_000m, MaxAmount = 200_000m });

        Assert.Equal(matches, band.Matches(Request(amount)));
    }

    [Fact]
    public void RequestWithoutAmount_NeverMatchesAnAmountRule()
    {
        Assert.False(Rule(Any with { MinAmount = 0m }).Matches(Request(amount: null)));
        Assert.True(Rule(Any with { MinAmount = 0m }).Matches(Request(amount: 0m)));
    }

    [Fact]
    public void AllConditions_MustHold()
    {
        var rule = Rule(new RuleConditions(It, Purchase, 50_000m, null, null));

        Assert.True(rule.Matches(Request(60_000m, Purchase)));
        Assert.False(rule.Matches(Request(60_000m, Purchase, ancestry: [Finance])));
        Assert.False(rule.Matches(Request(10_000m, Purchase)));
    }

    [Theory]
    [InlineData(-1, null, "flow_rule.amount_range")]
    [InlineData(null, 0, "flow_rule.amount_range")]
    [InlineData(100, 100, "flow_rule.amount_range")]
    [InlineData(200, 100, "flow_rule.amount_range")]
    public void InvalidAmountLimits_AreRejected(int? min, int? max, string code)
    {
        var error = Assert.Throws<DomainValidationException>(() => Rule(Any with { MinAmount = min, MaxAmount = max }));
        Assert.Equal(code, error.Code);
    }

    [Fact]
    public void EvaluationOrder_StartsAt1_AndTheFlowKeyIsNormalized()
    {
        Assert.Equal("flow_rule.order_invalid",
            Assert.Throws<DomainValidationException>(() => new ApprovalFlowRule("Rule", 0, "flow", Any)).Code);

        Assert.Equal("large-purchase", new ApprovalFlowRule(" Rule ", 1, " Large-Purchase ", Any).FlowKey);
    }

    [Fact]
    public void DeactivatedRule_CannotBeChanged()
    {
        var rule = Rule(Any);
        rule.Deactivate();

        var error = Assert.Throws<DomainRuleViolationException>(() => rule.Update("Again", 11, "flow", Any));

        Assert.Equal("flow_rule.inactive", error.Code);
        Assert.False(rule.IsActive);
    }
}
