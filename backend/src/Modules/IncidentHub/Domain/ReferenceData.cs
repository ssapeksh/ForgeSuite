namespace ForgeSuite.Modules.IncidentHub.Domain;

// Reference data (DB design M10–M12): seeded with fixed ids in the migration, so every environment has the same rows.
// Read-only through the API for now (ADR-017 decision 8a); disabled or deactivated, never deleted.

public enum IncidentPriority
{
    P1Critical,
    P2High,
    P3Medium,
    P4Low,
}

/// <summary>What kind of problem an incident is. Categories can specialise an SLA policy.</summary>
public sealed class IncidentCategory
{
    private IncidentCategory()
    {
        Code = string.Empty;
        Name = string.Empty;
    }

    internal IncidentCategory(int id, string code, string name, bool isActive = true)
    {
        Id = id;
        Code = code;
        Name = name;
        IsActive = isActive;
    }

    public int Id { get; private set; }
    public string Code { get; private set; }
    public string Name { get; private set; }
    public bool IsActive { get; private set; }

    public const int SecurityId = 4;

    internal static IReadOnlyList<IncidentCategory> Seed { get; } =
    [
        new(1, "APP", "Application"),
        new(2, "INFRA", "Infrastructure"),
        new(3, "INV", "Inventory"),
        new(SecurityId, "SEC", "Security"),
    ];
}

/// <summary>
/// How fast an incident must be answered (response) and fixed (resolution), around the clock, in UTC (ADR-017). A
/// policy for a priority with no category is that priority's default; one with a category overrides it for that category.
/// </summary>
public sealed class SlaPolicy
{
    private SlaPolicy()
    {
    }

    internal SlaPolicy(int id, IncidentPriority priority, int? categoryId, int responseTargetMinutes, int resolutionTargetMinutes,
        DateTimeOffset effectiveFromUtc, bool isEnabled = true)
    {
        if (responseTargetMinutes <= 0 || resolutionTargetMinutes < responseTargetMinutes)
            throw new ArgumentException("Targets must be positive, and resolution can't come before response.");
        Id = id;
        Priority = priority;
        CategoryId = categoryId;
        ResponseTargetMinutes = responseTargetMinutes;
        ResolutionTargetMinutes = resolutionTargetMinutes;
        EffectiveFromUtc = effectiveFromUtc;
        IsEnabled = isEnabled;
    }

    public int Id { get; private set; }
    public IncidentPriority Priority { get; private set; }
    public int? CategoryId { get; private set; }
    public int ResponseTargetMinutes { get; private set; }
    public int ResolutionTargetMinutes { get; private set; }
    public bool IsEnabled { get; private set; }
    public DateTimeOffset EffectiveFromUtc { get; private set; }

    /// <summary>The deadlines for an incident whose clock starts at <paramref name="start"/>: 24/7, no pauses (ADR-017).</summary>
    public SlaDeadlines DeadlinesFrom(DateTimeOffset start) =>
        new(start.AddMinutes(ResponseTargetMinutes), start.AddMinutes(ResolutionTargetMinutes));

    /// <summary>
    /// The policy that applies: the enabled, already effective policy for this priority AND category; else the one for
    /// this priority with no category; else none (the incident then has no SLA). Several candidates of the same kind
    /// can't happen while the unique index on (Priority, CategoryId) for enabled policies holds; the latest wins.
    /// </summary>
    public static SlaPolicy? Choose(IEnumerable<SlaPolicy> policies, IncidentPriority priority, int categoryId, DateTimeOffset now)
    {
        var applicable = policies.Where(p => p.IsEnabled && p.Priority == priority && p.EffectiveFromUtc <= now).ToList();
        return applicable.Where(p => p.CategoryId == categoryId).MaxBy(p => p.EffectiveFromUtc)
            ?? applicable.Where(p => p.CategoryId is null).MaxBy(p => p.EffectiveFromUtc);
    }

    internal static readonly DateTimeOffset SeededFrom = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);

    // DB design M11: P1 15 min / 4 h · P2 30 min / 8 h · P3 4 h / 3 d · P4 1 d / 5 d. Security incidents of P2 are
    // answered as fast as P1 (an example of a category override).
    internal static IReadOnlyList<SlaPolicy> Seed { get; } =
    [
        new(1, IncidentPriority.P1Critical, null, 15, 4 * 60, SeededFrom),
        new(2, IncidentPriority.P2High, null, 30, 8 * 60, SeededFrom),
        new(3, IncidentPriority.P3Medium, null, 4 * 60, 3 * 24 * 60, SeededFrom),
        new(4, IncidentPriority.P4Low, null, 24 * 60, 5 * 24 * 60, SeededFrom),
        new(5, IncidentPriority.P2High, IncidentCategory.SecurityId, 15, 4 * 60, SeededFrom),
    ];
}

/// <summary>Both SLA deadlines of one incident.</summary>
public readonly record struct SlaDeadlines(DateTimeOffset ResponseDueAtUtc, DateTimeOffset ResolutionDueAtUtc);

/// <summary>
/// When to escalate, as a percentage of an SLA target's time elapsed (DB design M12). Used by the escalation job (P3-2).
/// </summary>
public sealed class EscalationLevel
{
    private EscalationLevel()
    {
        Name = string.Empty;
    }

    internal EscalationLevel(int id, int stage, string name, int triggerPercent, bool isActive = true)
    {
        Id = id;
        Stage = stage;
        Name = name;
        TriggerPercent = triggerPercent;
        IsActive = isActive;
    }

    public int Id { get; private set; }
    public int Stage { get; private set; }
    public string Name { get; private set; }
    public int TriggerPercent { get; private set; }
    public bool IsActive { get; private set; }

    internal static IReadOnlyList<EscalationLevel> Seed { get; } =
    [
        new(1, 1, "Warning", 80),
        new(2, 2, "Breached", 100),
        new(3, 3, "Critical", 150),
    ];
}
