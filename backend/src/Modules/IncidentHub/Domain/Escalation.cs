namespace ForgeSuite.Modules.IncidentHub.Domain;

/// <summary>Which SLA target an escalation is about.</summary>
public enum SlaTargetType
{
    Response,
    Resolution,
}

public enum EscalationTrigger
{
    System,
    Manual,
}

/// <summary>
/// One escalation stage reached for one target of one incident (DB design §6, ADR-017 §7). A record, not a status:
/// the incident's lifecycle doesn't change. Unique per (incident, target type, stage), so however many job runs or API
/// copies try, each stage is recorded once. Append-only.
/// </summary>
public sealed class EscalationRecord
{
    public const int ActionMaxLength = 500;

    private EscalationRecord()
    {
        Action = string.Empty;
    }

    private EscalationRecord(Guid incidentId, SlaTargetType targetType, EscalationLevel level, DateTimeOffset? dueAtUtc,
        DateTimeOffset escalatedAtUtc, EscalationTrigger triggeredBy, Guid? actorId, EscalationTarget? target, string action)
    {
        IncidentId = incidentId;
        TargetType = targetType;
        EscalationLevelId = level.Id;
        Stage = level.Stage;
        DueAtUtc = dueAtUtc;
        EscalatedAtUtc = escalatedAtUtc;
        TriggeredBy = triggeredBy;
        ActorId = actorId;
        TargetPositionId = target?.PositionId;
        Action = action.Length > ActionMaxLength ? action[..ActionMaxLength] : action;
    }

    public long Id { get; private set; }
    public Guid IncidentId { get; private set; }
    public SlaTargetType TargetType { get; private set; }
    public int EscalationLevelId { get; private set; }
    public int Stage { get; private set; }

    /// <summary>When the stage became due (start + its percentage of the target); null for a manual one without an SLA.</summary>
    public DateTimeOffset? DueAtUtc { get; private set; }

    public DateTimeOffset EscalatedAtUtc { get; private set; }
    public EscalationTrigger TriggeredBy { get; private set; }

    /// <summary>Who escalated by hand; null for the job.</summary>
    public Guid? ActorId { get; private set; }

    /// <summary>The position it was escalated to (ADR-017 decision 3 of P3-2); null means the support queue.</summary>
    public int? TargetPositionId { get; private set; }

    public string Action { get; private set; }

    /// <summary>The job found a stage due (ADR-016 host).</summary>
    public static EscalationRecord System(Guid incidentId, DueEscalation due, EscalationTarget? target, DateTimeOffset now) =>
        new(incidentId, due.TargetType, due.Level, due.DueAtUtc, now, EscalationTrigger.System, actorId: null, target,
            $"{due.Level.Name} ({due.Level.TriggerPercent} % of the {Describe(due.TargetType)} target): {To(target)}");

    /// <summary>Support escalated by hand, with a reason; recorded as the next stage of the resolution target.</summary>
    public static EscalationRecord Manual(Guid incidentId, EscalationLevel level, DateTimeOffset? dueAtUtc, EscalationTarget? target,
        Guid actorId, string reason, DateTimeOffset now) =>
        new(incidentId, SlaTargetType.Resolution, level, dueAtUtc, now, EscalationTrigger.Manual, actorId, target,
            $"{level.Name} (by hand): {To(target)}. {reason}");

    private static string Describe(SlaTargetType type) => type == SlaTargetType.Response ? "response" : "resolution";

    private static string To(EscalationTarget? target) =>
        target is null ? "support queue (no assignee)" : $"escalated to {target.Title}";
}

/// <summary>A position an escalation goes to, with its title for the record.</summary>
public sealed record EscalationTarget(int PositionId, string Title);

/// <summary>Where an incident stands against its SLA, as escalation needs it.</summary>
public sealed record SlaProgress(DateTimeOffset StartedAtUtc, DateTimeOffset? ResponseDueAtUtc, DateTimeOffset? ResolutionDueAtUtc,
    DateTimeOffset? FirstRespondedAtUtc, DateTimeOffset? ResolvedAtUtc);

/// <summary>A stage that is due and not yet recorded.</summary>
public sealed record DueEscalation(SlaTargetType TargetType, EscalationLevel Level, DateTimeOffset DueAtUtc);

/// <summary>
/// Which escalation stages are due (ADR-017 §7). A stage of a target is due once its percentage of the target's time
/// has passed (80 / 100 / 150 %) and the target wasn't met before that moment: no response yet (or a late one) for the
/// response target; not resolved (or resolved late) for the resolution target. Every missed stage counts, each with the
/// time it really became due (decision 2a), so a run after downtime catches up honestly.
/// </summary>
public static class EscalationSchedule
{
    public static IReadOnlyList<DueEscalation> Due(SlaProgress progress, IEnumerable<EscalationLevel> levels,
        IReadOnlySet<(SlaTargetType Type, int Stage)> recorded, DateTimeOffset now)
    {
        var due = new List<DueEscalation>();
        foreach (var level in levels.Where(l => l.IsActive))
        {
            Add(SlaTargetType.Response, progress.ResponseDueAtUtc, progress.FirstRespondedAtUtc, level);
            Add(SlaTargetType.Resolution, progress.ResolutionDueAtUtc, progress.ResolvedAtUtc, level);
        }

        return due.OrderBy(d => d.DueAtUtc).ThenBy(d => d.TargetType).ToList();

        void Add(SlaTargetType type, DateTimeOffset? deadline, DateTimeOffset? metAt, EscalationLevel level)
        {
            if (deadline is not { } target || recorded.Contains((type, level.Stage)))
                return;
            var at = StageDueAt(progress.StartedAtUtc, target, level.TriggerPercent);
            if (at <= now && (metAt is null || metAt > at))
                due.Add(new DueEscalation(type, level, at));
        }
    }

    /// <summary>The moment <paramref name="percent"/> % of the time from start to deadline has passed.</summary>
    public static DateTimeOffset StageDueAt(DateTimeOffset start, DateTimeOffset deadline, int percent) =>
        start + TimeSpan.FromTicks((deadline - start).Ticks * percent / 100);
}
