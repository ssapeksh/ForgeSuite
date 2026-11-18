using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Contracts.Organization;
using ForgeSuite.Modules.FlowForge.Domain;

namespace ForgeSuite.Modules.FlowForge.Application;

public sealed record CreateApprovalFlowCommand(string Key, string Name, IReadOnlyList<ApprovalStepDefinition> Steps);

public sealed class CreateApprovalFlow(IApprovalFlowStore store, IOrganizationDirectory directory, TimeProvider clock)
{
    public async Task<ApprovalFlow> HandleAsync(CreateApprovalFlowCommand command, CancellationToken cancellationToken)
    {
        var flow = new ApprovalFlow(command.Key, command.Name, command.Steps, clock);
        if (await store.FlowKeyExistsAsync(flow.Key, cancellationToken))
            throw new DomainRuleViolationException("flow.key_taken", $"A flow with key '{flow.Key}' already exists; change it with PUT instead.");
        await directory.EnsureFixedPositionsUsableAsync(command.Steps, cancellationToken);

        store.Add(flow);
        await store.SaveChangesAsync(cancellationToken);
        return flow;
    }
}

public sealed record UpdateApprovalFlowCommand(string Key, string Name, IReadOnlyList<ApprovalStepDefinition> Steps, IfMatch IfMatch);

/// <summary>
/// Adds the next version of a flow. Requests already submitted keep the steps they were given. Needs If-Match on the
/// current version, so an admin can't build version N+1 on top of a version someone else already replaced (ADR-004).
/// </summary>
public sealed class UpdateApprovalFlow(IApprovalFlowStore store, IOrganizationDirectory directory, TimeProvider clock)
{
    public async Task<ApprovalFlow> HandleAsync(UpdateApprovalFlowCommand command, CancellationToken cancellationToken)
    {
        var current = await store.RequireFlowAsync(command.Key, cancellationToken);
        store.EnsureVersion(current, command.IfMatch);
        await directory.EnsureFixedPositionsUsableAsync(command.Steps, cancellationToken);

        var next = current.CreateNextVersion(command.Name, command.Steps, clock);
        store.Add(next);
        await store.SaveChangesAsync(cancellationToken);
        return next;
    }
}

public sealed class DeactivateApprovalFlow(IApprovalFlowStore store)
{
    public async Task<ApprovalFlow> HandleAsync(string key, IfMatch? ifMatch, CancellationToken cancellationToken)
    {
        var flow = await store.RequireFlowAsync(key, cancellationToken);
        store.EnsureVersion(flow, ifMatch);
        flow.Deactivate(usedByActiveRules: await store.HasActiveRulesForFlowAsync(flow.Key, cancellationToken));
        await store.SaveChangesAsync(cancellationToken);
        return flow;
    }
}

/// <summary>Deactivated → active again (P6-5a). Its steps are used as they are; a fixed position that is inactive now is skipped at submit, as always.</summary>
public sealed class ReactivateApprovalFlow(IApprovalFlowStore store)
{
    public async Task<ApprovalFlow> HandleAsync(string key, IfMatch? ifMatch, CancellationToken cancellationToken)
    {
        var flow = await store.RequireFlowAsync(key, cancellationToken);
        store.EnsureVersion(flow, ifMatch);
        flow.Reactivate();
        await store.SaveChangesAsync(cancellationToken);
        return flow;
    }
}

public sealed record ApprovalFlowRuleInput(
    string Name, int EvaluationOrder, string FlowKey, int? DepartmentId, string? RequestTypeCode,
    decimal? MinAmount, decimal? MaxAmount, RequestPriority? Priority);

public sealed class CreateApprovalFlowRule(
    IApprovalFlowStore store, IBusinessRequestStore requests, IOrganizationDirectory directory)
{
    public async Task<ApprovalFlowRule> HandleAsync(ApprovalFlowRuleInput input, CancellationToken cancellationToken)
    {
        var conditions = await ApprovalFlowRuleChecks.ToConditionsAsync(input, store, requests, directory, cancellationToken);
        var rule = new ApprovalFlowRule(input.Name, input.EvaluationOrder, input.FlowKey, conditions);
        await ApprovalFlowRuleChecks.EnsureOrderFreeAsync(store, rule.EvaluationOrder, exceptRuleId: null, cancellationToken);

        store.Add(rule);
        await store.SaveChangesAsync(cancellationToken);
        return rule;
    }
}

public sealed class UpdateApprovalFlowRule(
    IApprovalFlowStore store, IBusinessRequestStore requests, IOrganizationDirectory directory)
{
    public async Task<ApprovalFlowRule> HandleAsync(int id, ApprovalFlowRuleInput input, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        var rule = await store.RequireRuleAsync(id, cancellationToken);
        store.EnsureVersion(rule, ifMatch);
        var conditions = await ApprovalFlowRuleChecks.ToConditionsAsync(input, store, requests, directory, cancellationToken);
        rule.Update(input.Name, input.EvaluationOrder, input.FlowKey, conditions);
        await ApprovalFlowRuleChecks.EnsureOrderFreeAsync(store, rule.EvaluationOrder, rule.Id, cancellationToken);

        await store.SaveChangesAsync(cancellationToken);
        return rule;
    }
}

public sealed class DeactivateApprovalFlowRule(IApprovalFlowStore store)
{
    public async Task<ApprovalFlowRule> HandleAsync(int id, IfMatch? ifMatch, CancellationToken cancellationToken)
    {
        var rule = await store.RequireRuleAsync(id, cancellationToken);
        store.EnsureVersion(rule, ifMatch);
        rule.Deactivate();
        await store.SaveChangesAsync(cancellationToken);
        return rule;
    }
}

/// <summary>
/// Deactivated → active again (P6-5b). Only if it could be created as it is today: its flow is active, its department
/// (if any) exists and is active, and no other active rule has its evaluation order (409 otherwise).
/// </summary>
public sealed class ReactivateApprovalFlowRule(IApprovalFlowStore store, IOrganizationDirectory directory)
{
    public async Task<ApprovalFlowRule> HandleAsync(int id, IfMatch? ifMatch, CancellationToken cancellationToken)
    {
        var rule = await store.RequireRuleAsync(id, cancellationToken);
        store.EnsureVersion(rule, ifMatch);

        if (await store.FindCurrentFlowAsync(rule.FlowKey, cancellationToken) is not { IsActive: true })
            throw new DomainRuleViolationException("flow_rule.flow_inactive", $"Flow '{rule.FlowKey}' is deactivated. Reactivate it first, or point the rule elsewhere.");
        if (rule.DepartmentId is { } departmentId && await directory.GetDepartmentAsync(departmentId, cancellationToken) is not { IsActive: true })
            throw new DomainRuleViolationException("flow_rule.department_inactive", $"Department {departmentId} is inactive.");
        await ApprovalFlowRuleChecks.EnsureOrderFreeAsync(store, rule.EvaluationOrder, rule.Id, cancellationToken);

        rule.Reactivate();
        await store.SaveChangesAsync(cancellationToken);
        return rule;
    }
}

internal static class ApprovalFlowRuleChecks
{
    /// <summary>Checks everything the rule refers to (flow, department, request type) and builds its conditions.</summary>
    public static async Task<RuleConditions> ToConditionsAsync(ApprovalFlowRuleInput input, IApprovalFlowStore store,
        IBusinessRequestStore requests, IOrganizationDirectory directory, CancellationToken cancellationToken)
    {
        var flowKey = ApprovalFlow.NormalizeKey(input.FlowKey);
        switch (await store.FindCurrentFlowAsync(flowKey, cancellationToken))
        {
            case null:
                throw new DomainValidationException("flow_rule.flow_unknown", $"Flow '{flowKey}' doesn't exist.");
            case { IsActive: false }:
                throw new DomainRuleViolationException("flow_rule.flow_inactive", $"Flow '{flowKey}' is deactivated.");
        }

        if (input.DepartmentId is { } departmentId)
        {
            switch (await directory.GetDepartmentAsync(departmentId, cancellationToken))
            {
                case null:
                    throw new DomainValidationException("flow_rule.department_unknown", $"Department {departmentId} doesn't exist.");
                case { IsActive: false }:
                    throw new DomainRuleViolationException("flow_rule.department_inactive", $"Department {departmentId} is inactive.");
            }
        }

        int? requestTypeId = string.IsNullOrWhiteSpace(input.RequestTypeCode)
            ? null
            : (await requests.RequireActiveRequestTypeAsync(input.RequestTypeCode, cancellationToken)).Id;

        return new RuleConditions(input.DepartmentId, requestTypeId, input.MinAmount, input.MaxAmount, input.Priority);
    }

    public static async Task EnsureOrderFreeAsync(IApprovalFlowStore store, int evaluationOrder, int? exceptRuleId, CancellationToken cancellationToken)
    {
        if (await store.IsEvaluationOrderTakenAsync(evaluationOrder, exceptRuleId, cancellationToken))
            throw new DomainRuleViolationException("flow_rule.order_taken",
                $"Another active rule already has evaluation order {evaluationOrder}; the order decides which rule wins, so it must be unique.");
    }
}

internal static class ApprovalFlowUseCaseExtensions
{
    public static async Task<ApprovalFlow> RequireFlowAsync(this IApprovalFlowStore store, string key, CancellationToken cancellationToken)
    {
        var normalized = key.Trim().ToLowerInvariant();
        return await store.FindCurrentFlowAsync(normalized, cancellationToken)
            ?? throw new DomainNotFoundException("flow.not_found", $"Flow '{normalized}' doesn't exist.");
    }

    public static async Task<ApprovalFlowRule> RequireRuleAsync(this IApprovalFlowStore store, int id, CancellationToken cancellationToken) =>
        await store.FindRuleAsync(id, cancellationToken)
        ?? throw new DomainNotFoundException("flow_rule.not_found", $"Rule {id} doesn't exist.");

    /// <summary>A FixedPosition step must name a position that exists and is active when the flow is saved.</summary>
    public static async Task EnsureFixedPositionsUsableAsync(
        this IOrganizationDirectory directory, IReadOnlyList<ApprovalStepDefinition> steps, CancellationToken cancellationToken)
    {
        foreach (var positionId in steps.Select(s => s.Rule).OfType<FixedPositionRule>().Select(r => r.PositionId).Distinct())
        {
            switch (await directory.GetPositionAsync(positionId, cancellationToken))
            {
                case null:
                    throw new DomainValidationException("flow.position_unknown", $"Position {positionId} doesn't exist.");
                case { IsActive: false }:
                    throw new DomainRuleViolationException("flow.position_inactive", $"Position {positionId} is inactive.");
            }
        }
    }
}
