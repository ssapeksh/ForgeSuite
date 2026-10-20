using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Contracts.Organization;
using ForgeSuite.Modules.FlowForge.Domain;

namespace ForgeSuite.Modules.FlowForge.Application.Approvals;

/// <summary>What a resolver knows about the request being routed.</summary>
public sealed record RoutingContext(Guid CreatorId, AssignmentInfo RaisedFrom);

/// <summary>Finds the approver position for one kind of <see cref="ApproverRule"/> (Strategy pattern).</summary>
public interface IApproverResolver
{
    bool CanResolve(ApproverRule rule);

    /// <summary>The approver position and a note on how it was found; throws 409 request.no_approver when there is none.</summary>
    Task<(int PositionId, string? Note)> ResolveAsync(ApproverRule rule, RoutingContext context, CancellationToken cancellationToken);
}

/// <summary><see cref="ReportingLineRule"/>: go N positions up the reporting chain, then skip up as needed.</summary>
public sealed class ReportingLineResolver(IOrganizationDirectory directory) : IApproverResolver
{
    public bool CanResolve(ApproverRule rule) => rule is ReportingLineRule;

    public async Task<(int PositionId, string? Note)> ResolveAsync(ApproverRule rule, RoutingContext context, CancellationToken cancellationToken)
    {
        var levelsUp = ((ReportingLineRule)rule).LevelsUp;
        var chain = await directory.GetReportingChainAsync(context.RaisedFrom.PositionId, cancellationToken);
        return ApproverCandidates.PickFirstUsable(chain.Skip(levelsUp - 1), context.CreatorId,
            "There is no position above yours to approve this request.");
    }
}

/// <summary><see cref="UpToRankRule"/>: the nearest position up the reporting chain with at least the minimum rank.</summary>
public sealed class UpToRankResolver(IOrganizationDirectory directory) : IApproverResolver
{
    public bool CanResolve(ApproverRule rule) => rule is UpToRankRule;

    public async Task<(int PositionId, string? Note)> ResolveAsync(ApproverRule rule, RoutingContext context, CancellationToken cancellationToken)
    {
        var minRank = ((UpToRankRule)rule).MinRank;
        var chain = await directory.GetReportingChainAsync(context.RaisedFrom.PositionId, cancellationToken);
        return ApproverCandidates.PickFirstUsable(chain.Where(p => p.Rank >= minRank), context.CreatorId,
            $"There is no position of rank {minRank} or above in your reporting line to approve this request.");
    }
}

/// <summary><see cref="FixedPositionRule"/>: that position, or the positions it reports to when it can't decide.</summary>
public sealed class FixedPositionResolver(IOrganizationDirectory directory) : IApproverResolver
{
    public bool CanResolve(ApproverRule rule) => rule is FixedPositionRule;

    public async Task<(int PositionId, string? Note)> ResolveAsync(ApproverRule rule, RoutingContext context, CancellationToken cancellationToken)
    {
        var positionId = ((FixedPositionRule)rule).PositionId;
        var position = await directory.GetPositionAsync(positionId, cancellationToken)
            ?? throw new DomainRuleViolationException("request.no_approver", $"The approval flow names position {positionId}, which doesn't exist.");

        // Same treatment as the reporting chain: an inactive position has no one who can decide.
        var holders = position.IsActive ? await directory.GetActiveHoldersAsync(positionId, cancellationToken) : [];
        var candidates = new List<PositionInChain> { new(position.PositionId, position.Title, position.Rank, position.DepartmentId, holders) };
        candidates.AddRange(await directory.GetReportingChainAsync(positionId, cancellationToken));

        return ApproverCandidates.PickFirstUsable(candidates, context.CreatorId, $"No one can approve as {position.Title}.");
    }
}

/// <summary>The skip-up rule every step kind shares (ADR-009/010).</summary>
internal static class ApproverCandidates
{
    /// <summary>
    /// The first candidate someone other than the requester can decide for. Vacant positions and positions
    /// held only by the requester (separation of duties is per person) are skipped and named in the note.
    /// </summary>
    public static (int PositionId, string? Note) PickFirstUsable(IEnumerable<PositionInChain> candidates, Guid creatorId, string noCandidatesMessage)
    {
        var skipped = new List<string>();
        foreach (var candidate in candidates)
        {
            if (candidate.IsVacant)
            {
                skipped.Add($"{candidate.Title} (vacant)");
                continue;
            }

            if (candidate.HolderUserIds.All(holder => holder == creatorId))
            {
                skipped.Add($"{candidate.Title} (held only by the requester)");
                continue;
            }

            var note = skipped.Count == 0 ? null : $"Skipped {string.Join(", ", skipped)}; routed to {candidate.Title}.";
            return (candidate.PositionId, note);
        }

        throw new DomainRuleViolationException("request.no_approver",
            skipped.Count == 0 ? noCandidatesMessage : $"No one can approve this request: {string.Join(", ", skipped)}.");
    }
}

/// <summary>Turns a flow into concrete steps for one request, using the resolver for each step's rule.</summary>
public sealed class ApprovalRouter(IEnumerable<IApproverResolver> resolvers)
{
    public async Task<IReadOnlyList<ResolvedApprovalStep>> RouteAsync(ApprovalFlow flow, RoutingContext context, CancellationToken cancellationToken)
    {
        var steps = new List<ResolvedApprovalStep>();
        foreach (var step in flow.Steps.OrderBy(s => s.StepNumber))
        {
            var rule = step.Rule;
            var resolver = resolvers.FirstOrDefault(r => r.CanResolve(rule))
                ?? throw new InvalidOperationException($"No resolver registered for {rule.GetType().Name}.");
            var (positionId, note) = await resolver.ResolveAsync(rule, context, cancellationToken);

            // The same position approving twice adds nothing: its first step covers the later one ("skip duplicate approvers").
            var earlier = steps.FindIndex(s => s.ApproverPositionId == positionId);
            if (earlier >= 0)
            {
                var covered = $"Also covers '{step.Name}' (same approver position).";
                steps[earlier] = steps[earlier] with { Note = steps[earlier].Note is { } existing ? $"{existing} {covered}" : covered };
                continue;
            }

            steps.Add(new ResolvedApprovalStep(steps.Count + 1, step.Name, positionId, note));
        }

        return steps;
    }
}

/// <summary>Chooses the flow for a request: the first active rule that matches, otherwise the default flow (ADR-010).</summary>
public sealed class ApprovalFlowSelector(IApprovalFlowStore store, IOrganizationDirectory directory)
{
    public async Task<ApprovalFlow> SelectAsync(BusinessRequest request, CancellationToken cancellationToken)
    {
        var ancestry = request.DepartmentId is { } departmentId
            ? await directory.GetDepartmentAncestryAsync(departmentId, cancellationToken)
            : [];
        var facts = new RoutingFacts(ancestry, request.RequestTypeId, request.Amount, request.Priority);

        foreach (var rule in await store.GetActiveRulesAsync(cancellationToken))
        {
            // Rules can only point at active flows (checked on save and on deactivation); skip one that slipped through.
            if (rule.Matches(facts) && await store.FindCurrentFlowAsync(rule.FlowKey, cancellationToken) is { IsActive: true } flow)
                return flow;
        }

        return await store.FindCurrentFlowAsync(ApprovalFlow.DefaultKey, cancellationToken)
            ?? throw new InvalidOperationException("The default approval flow is missing; apply the FlowForge migrations.");
    }
}
