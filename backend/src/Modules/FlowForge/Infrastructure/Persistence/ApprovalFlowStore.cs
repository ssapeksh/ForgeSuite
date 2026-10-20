using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.FlowForge.Application;
using ForgeSuite.Modules.FlowForge.Domain;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.FlowForge.Infrastructure.Persistence;

internal sealed class ApprovalFlowStore(FlowForgeDbContext db) : IApprovalFlowStore
{
    public Task<ApprovalFlow?> FindCurrentFlowAsync(string key, CancellationToken cancellationToken) =>
        db.ApprovalFlows.Include(x => x.Steps).SingleOrDefaultAsync(x => x.Key == key && x.IsCurrent, cancellationToken);

    public Task<bool> FlowKeyExistsAsync(string key, CancellationToken cancellationToken) =>
        db.ApprovalFlows.AnyAsync(x => x.Key == key, cancellationToken);

    public async Task<IReadOnlyList<ApprovalFlowRule>> GetActiveRulesAsync(CancellationToken cancellationToken) =>
        await db.ApprovalFlowRules.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.EvaluationOrder).ToListAsync(cancellationToken);

    public Task<bool> HasActiveRulesForFlowAsync(string flowKey, CancellationToken cancellationToken) =>
        db.ApprovalFlowRules.AnyAsync(x => x.IsActive && x.FlowKey == flowKey, cancellationToken);

    public Task<bool> IsEvaluationOrderTakenAsync(int evaluationOrder, int? exceptRuleId, CancellationToken cancellationToken) =>
        db.ApprovalFlowRules.AnyAsync(x => x.IsActive && x.EvaluationOrder == evaluationOrder && x.Id != exceptRuleId, cancellationToken);

    public Task<ApprovalFlowRule?> FindRuleAsync(int id, CancellationToken cancellationToken) =>
        db.ApprovalFlowRules.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public void EnsureVersion(ApprovalFlow flow, IfMatch? ifMatch) => db.EnsureMatches(flow, ifMatch, $"flow '{flow.Key}'");

    public void EnsureVersion(ApprovalFlowRule rule, IfMatch? ifMatch) => db.EnsureMatches(rule, ifMatch, $"rule {rule.Id}");

    public void Add(ApprovalFlow flow) => db.ApprovalFlows.Add(flow);

    public void Add(ApprovalFlowRule rule) => db.ApprovalFlowRules.Add(rule);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
