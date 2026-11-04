using ForgeSuite.BuildingBlocks.BackgroundJobs;
using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Contracts.Organization;
using ForgeSuite.Modules.IncidentHub.Domain;

namespace ForgeSuite.Modules.IncidentHub.Application;

/// <summary>An open incident the escalation job should look at, with the stages already recorded for it.</summary>
public sealed record EscalationCandidate(Guid IncidentId, long IncidentNumber, Guid? AssigneeId, SlaProgress Progress,
    IReadOnlySet<(SlaTargetType Type, int Stage)> Recorded);

/// <summary>What escalation needs from persistence; implemented in Infrastructure.</summary>
public interface IEscalationStore
{
    Task<IReadOnlyList<EscalationLevel>> ActiveLevelsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Open incidents (number above <paramref name="afterNumber"/>, ascending) that have passed
    /// <paramref name="minPercent"/> % of a target they haven't met and haven't recorded every stage for it yet.
    /// </summary>
    Task<IReadOnlyList<EscalationCandidate>> CandidatesAsync(DateTimeOffset now, int minPercent, int stageCount, long afterNumber, int batchSize,
        CancellationToken cancellationToken);

    /// <summary>The stages already recorded for one incident.</summary>
    Task<IReadOnlySet<(SlaTargetType Type, int Stage)>> RecordedAsync(Guid incidentId, CancellationToken cancellationToken);

    /// <summary>
    /// Inserts the record in a transaction of its own. False when the unique index (incident, target type, stage) says
    /// someone else recorded that stage first: the job skips it; the escalate command answers 409.
    /// </summary>
    Task<bool> TryAddAsync(EscalationRecord record, CancellationToken cancellationToken);
}

/// <summary>
/// Where each stage goes (P3-2 decision 3a): stage 1 to the assignee's support position, stage n to the (n-1)th FILLED
/// position above it (vacant ones are skipped, as approvals do), the top of the chain if it runs out. No assignee, or one
/// who has left the support team: the support queue (no target). Scoped: the team is read once per job run or request.
/// </summary>
public sealed class EscalationTargets(IOrganizationDirectory directory, SupportTeam team)
{
    private IReadOnlyList<SupportTeamMember>? _members;

    public async Task<EscalationTarget?> ForAsync(Guid? assigneeId, int stage, CancellationToken cancellationToken)
    {
        if (assigneeId is not { } assignee)
            return null;

        _members ??= await team.MembersAsync(cancellationToken);
        var member = _members.FirstOrDefault(m => m.UserId == assignee);
        if (member is null)
            return null;

        var own = new EscalationTarget(member.PositionIds[0], member.PositionTitles[0]);
        if (stage <= 1)
            return own;

        var above = (await directory.GetReportingChainAsync(own.PositionId, cancellationToken)).Where(p => !p.IsVacant).ToList();
        if (above.Count == 0)
            return own;
        var target = above[Math.Min(stage - 2, above.Count - 1)];
        return new EscalationTarget(target.PositionId, target.Title);
    }
}

/// <summary>
/// The SLA escalation job (ADR-016 host, ADR-017 §7): records every stage that is due for every open incident. Safe
/// with several instances and with people escalating by hand: the unique index lets each stage in once, and a loser
/// just skips. Works through candidates in incident-number order, a batch at a time, at most <see cref="MaxBatchesPerRun"/>.
/// </summary>
public sealed class EscalateIncidents(IEscalationStore store, EscalationTargets targets, TimeProvider clock) : IPeriodicJob
{
    public const int MaxBatchesPerRun = 10;

    public async Task<int> RunOnceAsync(int batchSize, CancellationToken cancellationToken) =>
        (await RunAsync(batchSize, cancellationToken)).Recorded;

    /// <summary>Recorded: new escalation records. Skipped: stages someone else recorded between our read and our insert.</summary>
    public async Task<(int Recorded, int Skipped)> RunAsync(int batchSize, CancellationToken cancellationToken)
    {
        var levels = await store.ActiveLevelsAsync(cancellationToken);
        if (levels.Count == 0)
            return (0, 0);

        var now = clock.GetUtcNow();
        var (recorded, skipped, after) = (0, 0, 0L);
        for (var batch = 0; batch < MaxBatchesPerRun; batch++)
        {
            var candidates = await store.CandidatesAsync(now, levels.Min(l => l.TriggerPercent), levels.Count, after, batchSize, cancellationToken);
            foreach (var candidate in candidates)
            {
                foreach (var due in EscalationSchedule.Due(candidate.Progress, levels, candidate.Recorded, now))
                {
                    var target = await targets.ForAsync(candidate.AssigneeId, due.Level.Stage, cancellationToken);
                    if (await store.TryAddAsync(EscalationRecord.System(candidate.IncidentId, due, target, now), cancellationToken))
                        recorded++;
                    else
                        skipped++;
                }

                after = candidate.IncidentNumber;
            }

            if (candidates.Count < batchSize)
                break;
        }

        return (recorded, skipped);
    }
}

/// <summary>
/// Escalating by hand (support only, with a reason): records the next stage of the resolution target now. No If-Match:
/// it adds a record and doesn't change the incident; two people escalating at once get one record and one 409.
/// </summary>
public sealed class EscalateIncident(IIncidentStore incidents, IEscalationStore store, EscalationTargets targets, CurrentIncidentViewer viewer,
    TimeProvider clock)
{
    public async Task<EscalationRecord> HandleAsync(Guid id, string reason, CancellationToken cancellationToken)
    {
        var caller = await viewer.GetAsync(cancellationToken);
        if (!caller.SeesEverything)
            throw new DomainForbiddenException("incident.support_only", "Only support agents and admins can escalate incidents.");
        var incident = await incidents.RequireVisibleAsync(id, caller, cancellationToken);
        if (!incident.IsOpen)
            throw new DomainRuleViolationException("incident.invalid_transition", $"An incident that is {incident.Status} can't be escalated.");
        var text = (reason ?? string.Empty).Trim();
        if (text.Length is 0 or > 300)
            throw new DomainValidationException("incident.note_required", "Say why you're escalating (1–300 characters).");

        var recorded = await store.RecordedAsync(id, cancellationToken);
        var level = (await store.ActiveLevelsAsync(cancellationToken)).OrderBy(l => l.Stage)
            .FirstOrDefault(l => !recorded.Contains((SlaTargetType.Resolution, l.Stage)))
            ?? throw new DomainRuleViolationException("incident.fully_escalated", "Every escalation stage has been recorded for this incident.");

        var dueAt = incident.ResolutionDueAtUtc is { } deadline
            ? EscalationSchedule.StageDueAt(incident.CreatedAtUtc, deadline, level.TriggerPercent)
            : (DateTimeOffset?)null;
        var target = await targets.ForAsync(incident.AssigneeId, level.Stage, cancellationToken);
        var record = EscalationRecord.Manual(id, level, dueAt, target, caller.UserId, text, clock.GetUtcNow());
        return await store.TryAddAsync(record, cancellationToken)
            ? record
            : throw new DomainRuleViolationException("incident.escalation_race", "Someone escalated this incident at the same moment. Reload and try again.");
    }
}
