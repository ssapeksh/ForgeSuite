using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.Modules.FlowForge.Domain;

namespace ForgeSuite.Modules.FlowForge.Application;

/// <summary>Persistence port for approval flows and the rules that choose them (ADR-010).</summary>
public interface IApprovalFlowStore
{
    /// <summary>The current version of a flow with its steps, tracked for changes; null if the key doesn't exist.</summary>
    Task<ApprovalFlow?> FindCurrentFlowAsync(string key, CancellationToken cancellationToken);

    /// <summary>True if any version of the key exists, active or not.</summary>
    Task<bool> FlowKeyExistsAsync(string key, CancellationToken cancellationToken);

    /// <summary>Active rules in evaluation order.</summary>
    Task<IReadOnlyList<ApprovalFlowRule>> GetActiveRulesAsync(CancellationToken cancellationToken);

    Task<bool> HasActiveRulesForFlowAsync(string flowKey, CancellationToken cancellationToken);

    /// <summary>True if another active rule (not <paramref name="exceptRuleId"/>) already uses the evaluation order.</summary>
    Task<bool> IsEvaluationOrderTakenAsync(int evaluationOrder, int? exceptRuleId, CancellationToken cancellationToken);

    Task<ApprovalFlowRule?> FindRuleAsync(int id, CancellationToken cancellationToken);

    /// <summary>412 concurrency.stale when <paramref name="ifMatch"/> is given and doesn't match the loaded row (ADR-004).</summary>
    void EnsureVersion(ApprovalFlow flow, IfMatch? ifMatch);

    /// <inheritdoc cref="EnsureVersion(ApprovalFlow, IfMatch?)"/>
    void EnsureVersion(ApprovalFlowRule rule, IfMatch? ifMatch);

    void Add(ApprovalFlow flow);

    void Add(ApprovalFlowRule rule);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}
