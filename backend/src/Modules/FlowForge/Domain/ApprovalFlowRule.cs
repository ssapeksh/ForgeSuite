using System.Diagnostics.CodeAnalysis;
using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.Modules.FlowForge.Domain;

/// <summary>When a rule applies. Every condition left null means "any".</summary>
public sealed record RuleConditions(int? DepartmentId, int? RequestTypeId, decimal? MinAmount, decimal? MaxAmount, RequestPriority? Priority);

/// <summary>What routing knows about a request when choosing its flow.</summary>
/// <param name="DepartmentAncestry">The request's department followed by its ancestors (empty when unknown).</param>
public sealed record RoutingFacts(IReadOnlyCollection<int> DepartmentAncestry, int RequestTypeId, decimal? Amount, RequestPriority Priority);

/// <summary>
/// Chooses a flow for matching requests (ADR-010). Active rules are tried in <see cref="EvaluationOrder"/>
/// and the first match wins; when none matches, the default flow is used.
/// </summary>
public sealed class ApprovalFlowRule : IAuditable
{
    public const int MaxNameLength = 100;

    private ApprovalFlowRule()
    {
        Name = string.Empty;
        FlowKey = string.Empty;
    }

    public ApprovalFlowRule(string name, int evaluationOrder, string flowKey, RuleConditions conditions)
    {
        Set(name, evaluationOrder, flowKey, conditions);
        IsActive = true;
    }

    public int Id { get; private set; }
    public string Name { get; private set; }

    /// <summary>Lower runs first. Unique among active rules.</summary>
    public int EvaluationOrder { get; private set; }

    public string FlowKey { get; private set; }

    /// <summary>Matches requests from this department and every department below it.</summary>
    public int? DepartmentId { get; private set; }

    public int? RequestTypeId { get; private set; }

    /// <summary>Inclusive lower bound.</summary>
    public decimal? MinAmount { get; private set; }

    /// <summary>Exclusive upper bound, so consecutive bands (0–50,000, 50,000–…) don't overlap.</summary>
    public decimal? MaxAmount { get; private set; }

    public RequestPriority? Priority { get; private set; }
    public bool IsActive { get; private set; }

    /// <summary>Who created the rule and who changed it last: filled when it's saved (IAuditable, P6-5a).</summary>
    public Guid CreatedBy { get; private set; }

    public Guid UpdatedBy { get; private set; }

    public void Update(string name, int evaluationOrder, string flowKey, RuleConditions conditions)
    {
        if (!IsActive)
            throw new DomainRuleViolationException("flow_rule.inactive", "Deactivated rules can't be changed; create a new rule instead.");
        Set(name, evaluationOrder, flowKey, conditions);
    }

    public void Deactivate() => IsActive = false;

    /// <summary>Back in use (P6-5b). The use case checks what it points at (flow, department) and that its order is free.</summary>
    public void Reactivate() => IsActive = true;

    public bool Matches(RoutingFacts facts) =>
        (DepartmentId is not { } department || facts.DepartmentAncestry.Contains(department))
        && (RequestTypeId is not { } type || type == facts.RequestTypeId)
        && (Priority is not { } priority || priority == facts.Priority)
        && AmountMatches(facts.Amount);

    // A request without an amount never matches a rule that sets amount limits.
    private bool AmountMatches(decimal? amount) =>
        (MinAmount is null && MaxAmount is null)
        || (amount is { } value && (MinAmount is not { } min || value >= min) && (MaxAmount is not { } max || value < max));

    [MemberNotNull(nameof(Name), nameof(FlowKey))]
    private void Set(string name, int evaluationOrder, string flowKey, RuleConditions conditions)
    {
        if (evaluationOrder < 1)
            throw new DomainValidationException("flow_rule.order_invalid", "Evaluation order starts at 1.");
        if (conditions.MinAmount < 0 || conditions.MaxAmount <= 0)
            throw new DomainValidationException("flow_rule.amount_range", "Amount limits must be positive.");
        if (conditions is { MinAmount: { } min, MaxAmount: { } max } && min >= max)
            throw new DomainValidationException("flow_rule.amount_range", "MinAmount must be less than MaxAmount.");

        Name = name.Trim();
        EvaluationOrder = evaluationOrder;
        FlowKey = ApprovalFlow.NormalizeKey(flowKey);
        DepartmentId = conditions.DepartmentId;
        RequestTypeId = conditions.RequestTypeId;
        MinAmount = conditions.MinAmount;
        MaxAmount = conditions.MaxAmount;
        Priority = conditions.Priority;
    }
}
