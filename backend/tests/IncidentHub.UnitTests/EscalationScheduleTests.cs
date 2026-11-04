using ForgeSuite.Modules.IncidentHub.Domain;

namespace IncidentHub.UnitTests;

/// <summary>P3-2 (ADR-017 §7): which escalation stages are due, and when each became due.</summary>
public sealed class EscalationScheduleTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 4, 10, 0, 0, TimeSpan.Zero);
    private static readonly EscalationLevel[] Levels = [new(1, 1, "Warning", 80), new(2, 2, "Breached", 100), new(3, 3, "Critical", 150)];
    private static readonly HashSet<(SlaTargetType, int)> None = [];

    // P1: respond within 15 min, resolve within 4 h.
    private static SlaProgress P1(DateTimeOffset? respondedAt = null, DateTimeOffset? resolvedAt = null) =>
        new(T0, T0.AddMinutes(15), T0.AddHours(4), respondedAt, resolvedAt);

    private static List<(SlaTargetType, int, DateTimeOffset)> Due(SlaProgress progress, DateTimeOffset now,
        IReadOnlySet<(SlaTargetType, int)>? recorded = null, IEnumerable<EscalationLevel>? levels = null) =>
        EscalationSchedule.Due(progress, levels ?? Levels, recorded ?? None, now).Select(d => (d.TargetType, d.Level.Stage, d.DueAtUtc)).ToList();

    [Fact]
    public void AStage_IsDueAtItsPercentageOfTheTarget()
    {
        Assert.Empty(Due(P1(), T0.AddMinutes(11)));
        Assert.Equal([(SlaTargetType.Response, 1, T0.AddMinutes(12))], Due(P1(), T0.AddMinutes(12))); // 80 % of 15 min
        Assert.Equal(T0.AddMinutes(22.5), EscalationSchedule.StageDueAt(T0, T0.AddMinutes(15), 150));
    }

    [Fact]
    public void AfterDowntime_EveryMissedStageIsDue_EachAtItsOwnTime_OldestFirst()
    {
        var due = Due(P1(), T0.AddHours(5)); // nothing answered, nothing resolved, five hours later

        Assert.Equal(
            [
                (SlaTargetType.Response, 1, T0.AddMinutes(12)),
                (SlaTargetType.Response, 2, T0.AddMinutes(15)),
                (SlaTargetType.Response, 3, T0.AddMinutes(22.5)),
                (SlaTargetType.Resolution, 1, T0.AddMinutes(192)), // 80 % of 4 h = 3 h 12
                (SlaTargetType.Resolution, 2, T0.AddHours(4)),
            ],
            due); // resolution's 150 % (6 h) isn't due yet
    }

    [Fact]
    public void AMetTarget_StopsItsStages_ALateOneKeepsTheStagesItMissed()
    {
        Assert.DoesNotContain(Due(P1(respondedAt: T0.AddMinutes(10)), T0.AddHours(1)), d => d.Item1 == SlaTargetType.Response);
        Assert.Equal([1, 2], Due(P1(respondedAt: T0.AddMinutes(16)), T0.AddHours(1)).Where(d => d.Item1 == SlaTargetType.Response).Select(d => d.Item2));
        Assert.Equal([1], Due(P1(resolvedAt: T0.AddHours(3.5)), T0.AddHours(7)).Where(d => d.Item1 == SlaTargetType.Resolution).Select(d => d.Item2));
    }

    [Fact]
    public void RecordedStages_AreNotDueAgain()
    {
        var recorded = new HashSet<(SlaTargetType, int)> { (SlaTargetType.Response, 1), (SlaTargetType.Response, 2) };

        Assert.Equal([(SlaTargetType.Response, 3, T0.AddMinutes(22.5))], Due(P1(), T0.AddMinutes(30), recorded));
    }

    [Fact]
    public void NoSla_OrAnInactiveLevel_MeansNothingIsDue()
    {
        Assert.Empty(Due(new SlaProgress(T0, null, null, null, null), T0.AddYears(1)));
        Assert.Empty(Due(P1(), T0.AddMinutes(13), levels: [new EscalationLevel(1, 1, "Warning", 80, isActive: false)]));
    }

    [Fact]
    public void Records_SayWhatHappened_TheJobHasNoActor_APersonAlwaysDoes()
    {
        var due = new DueEscalation(SlaTargetType.Resolution, Levels[1], T0.AddHours(4));
        var system = EscalationRecord.System(Guid.NewGuid(), due, new EscalationTarget(7, "Support Lead"), T0.AddHours(4).AddMinutes(1));
        var queue = EscalationRecord.System(Guid.NewGuid(), due, target: null, T0.AddHours(4));
        var manual = EscalationRecord.Manual(Guid.NewGuid(), Levels[0], null, null, Guid.NewGuid(), "Customer is a hospital.", T0);

        Assert.Equal(("Breached (100 % of the resolution target): escalated to Support Lead", (Guid?)null, (int?)7, 2),
            (system.Action, system.ActorId, system.TargetPositionId, system.Stage));
        Assert.Equal("Breached (100 % of the resolution target): support queue (no assignee)", queue.Action);
        Assert.Equal((EscalationTrigger.Manual, SlaTargetType.Resolution, "Warning (by hand): support queue (no assignee). Customer is a hospital."),
            (manual.TriggeredBy, manual.TargetType, manual.Action));
        Assert.NotNull(manual.ActorId);
    }
}
