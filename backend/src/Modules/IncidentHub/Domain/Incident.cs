using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.Modules.IncidentHub.Domain;

/// <summary>The lifecycle (ADR-017): New → Assigned → InProgress → Resolved → Closed; Resolved can be reopened.</summary>
public enum IncidentStatus
{
    New,
    Assigned,
    InProgress,
    Resolved,
    Closed,
}

/// <summary>
/// Something broken that someone reported. The SLA deadlines are copied onto it when it's reported (a snapshot), so a
/// later policy change never moves the goalposts of an incident already open (DB design §6, ADR-017). Its status
/// history is written by the incident itself, in the same transaction as each change (the Slice D pattern).
/// </summary>
public sealed class Incident : IAuditable
{
    public const int TitleMinLength = 3;
    public const int TitleMaxLength = 200;
    public const int DescriptionMaxLength = 4000;
    public const string NumberPrefix = "INC-";

    private readonly List<IncidentStatusChange> _statusHistory = [];

    private Incident()
    {
        Title = string.Empty;
        Description = string.Empty;
    }

    public Guid Id { get; private set; }

    /// <summary>From the database sequence incidenthub.IncidentNumbers when the row is inserted; shown as INC-n.</summary>
    public long IncidentNumber { get; private set; }

    public string Title { get; private set; }
    public string Description { get; private set; }
    public int CategoryId { get; private set; }
    public IncidentPriority Priority { get; private set; }
    public IncidentStatus Status { get; private set; }
    public Guid ReportedBy { get; private set; }
    public Guid? AssigneeId { get; private set; }

    /// <summary>The policy the deadlines came from; null when no policy applied (then there are no deadlines either).</summary>
    public int? SlaPolicyId { get; private set; }

    public DateTimeOffset? ResponseDueAtUtc { get; private set; }
    public DateTimeOffset? ResolutionDueAtUtc { get; private set; }

    /// <summary>When the response target was met: the first assignment (ADR-017 decision 2a). Set in P3-1b.</summary>
    public DateTimeOffset? FirstRespondedAtUtc { get; private set; }

    public DateTimeOffset? ResolvedAtUtc { get; private set; }
    public DateTimeOffset? ClosedAtUtc { get; private set; }

    /// <summary>Where an incident raised by another module came from (Phase 5, ADR-008); null for people.</summary>
    public string? SourceModule { get; private set; }

    public string? SourceReference { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public Guid CreatedBy { get; private set; }
    public Guid UpdatedBy { get; private set; }

    /// <summary>Changes recorded by this instance (new ones only: commands never load the timeline).</summary>
    public IReadOnlyList<IncidentStatusChange> StatusHistory => _statusHistory;

    public string Number => FormatNumber(IncidentNumber);

    public static string FormatNumber(long incidentNumber) => $"{NumberPrefix}{incidentNumber}";

    /// <summary>Open: still somebody's job. Resolved and Closed incidents no longer count against an SLA.</summary>
    public bool IsOpen => Status is not (IncidentStatus.Resolved or IncidentStatus.Closed);

    /// <summary>
    /// Overdue at <paramref name="now"/>: open, and past the response deadline without a response, or past the
    /// resolution deadline. The list filter in IncidentQueries says the same thing in SQL.
    /// </summary>
    public bool IsOverdueAt(DateTimeOffset now) =>
        IsOpen && ((FirstRespondedAtUtc is null && ResponseDueAtUtc < now) || ResolutionDueAtUtc < now);

    /// <summary>
    /// Reports a new incident. <paramref name="policy"/> is the one <see cref="SlaPolicy.Choose"/> picked (or null);
    /// the clock for both deadlines starts now.
    /// </summary>
    public static Incident Report(string title, string description, IncidentCategory category, IncidentPriority priority,
        SlaPolicy? policy, Guid reportedBy, TimeProvider clock)
    {
        if (!category.IsActive)
            throw new DomainRuleViolationException("incident.category_inactive", $"Category '{category.Name}' is no longer in use.");
        if (policy is not null && policy.Priority != priority)
            throw new ArgumentException("Pass the policy chosen for this priority.", nameof(policy));

        var now = clock.GetUtcNow();
        var deadlines = policy?.DeadlinesFrom(now);
        var incident = new Incident
        {
            Id = Guid.NewGuid(),
            Title = Text(title, TitleMinLength, TitleMaxLength, "incident.title_invalid", "title"),
            Description = Text(description, 1, DescriptionMaxLength, "incident.description_invalid", "description"),
            CategoryId = category.Id,
            Priority = priority,
            Status = IncidentStatus.New,
            ReportedBy = reportedBy,
            SlaPolicyId = policy?.Id,
            ResponseDueAtUtc = deadlines?.ResponseDueAtUtc,
            ResolutionDueAtUtc = deadlines?.ResolutionDueAtUtc,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        incident.Record(null, reportedBy, now, policy is null ? "Reported; no SLA policy applies" : "Reported");
        return incident;
    }

    private void Record(IncidentStatus? from, Guid actorId, DateTimeOffset at, string? note) =>
        _statusHistory.Add(new IncidentStatusChange(Id, from, Status, actorId, note, at));

    private static string Text(string? value, int minLength, int maxLength, string code, string what)
    {
        var text = (value ?? string.Empty).Trim();
        if (text.Length < minLength || text.Length > maxLength)
            throw new DomainValidationException(code, $"The {what} must be {minLength}–{maxLength} characters.");
        return text;
    }
}

/// <summary>One line of an incident's status history. Append-only (DB design §2.3).</summary>
public sealed class IncidentStatusChange
{
    public const int NoteMaxLength = 500;

    private IncidentStatusChange()
    {
    }

    internal IncidentStatusChange(Guid incidentId, IncidentStatus? fromStatus, IncidentStatus toStatus, Guid actorId, string? note,
        DateTimeOffset occurredAtUtc)
    {
        IncidentId = incidentId;
        FromStatus = fromStatus;
        ToStatus = toStatus;
        ActorId = actorId;
        Note = note;
        OccurredAtUtc = occurredAtUtc;
    }

    public long Id { get; private set; }
    public Guid IncidentId { get; private set; }
    public IncidentStatus? FromStatus { get; private set; }
    public IncidentStatus ToStatus { get; private set; }
    public Guid ActorId { get; private set; }
    public string? Note { get; private set; }
    public DateTimeOffset OccurredAtUtc { get; private set; }
}
