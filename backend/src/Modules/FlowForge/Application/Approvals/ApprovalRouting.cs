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

/// <summary>
/// <see cref="ReportingLineRule"/>: go N positions up the reporting chain, then keep going up past
/// positions that are vacant or whose only holder is the creator (they can't approve their own request).
/// </summary>
public sealed class ReportingLineResolver(IOrganizationDirectory directory) : IApproverResolver
{
    public bool CanResolve(ApproverRule rule) => rule is ReportingLineRule;

    public async Task<(int PositionId, string? Note)> ResolveAsync(ApproverRule rule, RoutingContext context, CancellationToken cancellationToken)
    {
        var levelsUp = ((ReportingLineRule)rule).LevelsUp;
        var chain = await directory.GetReportingChainAsync(context.RaisedFrom.PositionId, cancellationToken);

        var skipped = new List<string>();
        for (var i = levelsUp - 1; i < chain.Count; i++)
        {
            var candidate = chain[i];
            if (candidate.IsVacant)
            {
                skipped.Add($"{candidate.Title} (vacant)");
                continue;
            }

            if (candidate.HolderUserIds.All(holder => holder == context.CreatorId))
            {
                skipped.Add($"{candidate.Title} (held only by the requester)");
                continue;
            }

            var note = skipped.Count == 0 ? null : $"Skipped {string.Join(", ", skipped)}; routed to {candidate.Title}.";
            return (candidate.PositionId, note);
        }

        throw new DomainRuleViolationException("request.no_approver",
            skipped.Count == 0
                ? "There is no position above yours to approve this request."
                : $"No one can approve this request: {string.Join(", ", skipped)}.");
    }
}

/// <summary>Turns a flow into concrete steps for one request, using the resolver for each step's rule.</summary>
public sealed class ApprovalRouter(IEnumerable<IApproverResolver> resolvers)
{
    public async Task<IReadOnlyList<ResolvedApprovalStep>> RouteAsync(ApprovalFlow flow, RoutingContext context, CancellationToken cancellationToken)
    {
        var steps = new List<ResolvedApprovalStep>();
        foreach (var (step, index) in flow.Steps.Select((s, i) => (s, i)))
        {
            var resolver = resolvers.FirstOrDefault(r => r.CanResolve(step.Rule))
                ?? throw new InvalidOperationException($"No resolver registered for {step.Rule.GetType().Name}.");
            var (positionId, note) = await resolver.ResolveAsync(step.Rule, context, cancellationToken);
            steps.Add(new ResolvedApprovalStep(index + 1, step.Name, positionId, note));
        }

        return steps;
    }
}
