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
    private readonly List<IncidentAssignmentChange> _assignmentHistory = [];
    private readonly List<IncidentComment> _comments = [];
    private readonly List<EscalationRecord> _escalations = [];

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

    public const int SourceModuleMaxLength = 32;
    public const int SourceReferenceMaxLength = 64;

    /// <summary>
    /// Where an incident raised by another module came from (Phase 5, ADR-008), e.g. "flowforge.request" and the request's
    /// id; null for people. At most one incident per source that isn't Closed (UX_Incidents_OpenSource).
    /// </summary>
    public string? SourceModule { get; private set; }

    public string? SourceReference { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public Guid CreatedBy { get; private set; }
    public Guid UpdatedBy { get; private set; }

    /// <summary>Changes recorded by this instance (new ones only: commands never load the timeline).</summary>
    public IReadOnlyList<IncidentStatusChange> StatusHistory => _statusHistory;

    /// <summary>Assignee changes recorded by this instance (new ones only).</summary>
    public IReadOnlyList<IncidentAssignmentChange> AssignmentHistory => _assignmentHistory;

    /// <summary>Comments added through this instance (new ones only; the read side queries IncidentComments).</summary>
    public IReadOnlyList<IncidentComment> Comments => _comments;

    /// <summary>
    /// The escalation records (P3-2). Written by the job and the escalate command as rows of their own, never through
    /// this list; it exists so queries can ask "escalated to one of my positions?" (visibility, ADR-017 §7).
    /// </summary>
    public IReadOnlyList<EscalationRecord> Escalations => _escalations;

    /// <summary>Where the incident stands against its SLA, for <see cref="EscalationSchedule"/>.</summary>
    public SlaProgress SlaProgress => new(CreatedAtUtc, ResponseDueAtUtc, ResolutionDueAtUtc, FirstRespondedAtUtc, ResolvedAtUtc);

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
        SlaPolicy? policy, Guid reportedBy, TimeProvider clock, IncidentSource? source = null)
    {
        if (source is not null && (string.IsNullOrWhiteSpace(source.Module) || source.Module.Length > SourceModuleMaxLength
                                   || string.IsNullOrWhiteSpace(source.Reference) || source.Reference.Length > SourceReferenceMaxLength))
            throw new ArgumentException("A source needs a module (at most 32 characters) and a reference (at most 64).", nameof(source));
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
            SourceModule = source?.Module,
            SourceReference = source?.Reference,
        };
        incident.Record(null, reportedBy, now, policy is null ? "Reported; no SLA policy applies" : "Reported");
        return incident;
    }

    // ---------- Lifecycle (ADR-017 transition table) ----------

    /// <summary>
    /// New, Assigned or InProgress → Assigned. Support only (the endpoint's role check; the assignee's support-team
    /// membership is checked by the use case). The first assignment meets the response target (decision 2a).
    /// </summary>
    public void Assign(Guid assigneeId, IncidentActor actor, TimeProvider clock)
    {
        RequireSupport(actor, "assign incidents");
        RequireStatus("assign", IncidentStatus.New, IncidentStatus.Assigned, IncidentStatus.InProgress);
        if (AssigneeId == assigneeId)
            throw new DomainRuleViolationException("incident.already_assigned", "The incident is already assigned to that person.");

        var now = clock.GetUtcNow();
        _assignmentHistory.Add(new IncidentAssignmentChange(Id, AssigneeId, assigneeId, actor.UserId, now));
        AssigneeId = assigneeId;
        FirstRespondedAtUtc ??= now;
        Move(IncidentStatus.Assigned, actor, now, note: null);
    }

    /// <summary>Assigned → InProgress, by the assignee (or an Admin).</summary>
    public void Start(IncidentActor actor, TimeProvider clock)
    {
        RequireStatus("start", IncidentStatus.Assigned);
        RequireAssignee(actor, "start");
        Move(IncidentStatus.InProgress, actor, clock.GetUtcNow(), note: null);
    }

    /// <summary>InProgress → Resolved, by the assignee (or an Admin), saying what fixed it.</summary>
    public void Resolve(string note, IncidentActor actor, TimeProvider clock)
    {
        RequireStatus("resolve", IncidentStatus.InProgress);
        RequireAssignee(actor, "resolve");
        var text = Note(note, "resolution");
        var now = clock.GetUtcNow();
        ResolvedAtUtc = now;
        Move(IncidentStatus.Resolved, actor, now, text);
    }

    /// <summary>
    /// Resolved → InProgress, by the reporter or support, saying why. The resolution deadline stays where it was: a
    /// reopened incident that's past it is overdue at once (decision 1a).
    /// </summary>
    public void Reopen(string note, IncidentActor actor, TimeProvider clock)
    {
        RequireStatus("reopen", IncidentStatus.Resolved);
        RequireReporterOrSupport(actor, "reopen");
        var text = Note(note, "reason");
        ResolvedAtUtc = null;
        Move(IncidentStatus.InProgress, actor, clock.GetUtcNow(), text);
    }

    /// <summary>Resolved → Closed, by the reporter or support. Final.</summary>
    public void Close(IncidentActor actor, TimeProvider clock)
    {
        RequireStatus("close", IncidentStatus.Resolved);
        RequireReporterOrSupport(actor, "close");
        var now = clock.GetUtcNow();
        ClosedAtUtc = now;
        Move(IncidentStatus.Closed, actor, now, note: null);
    }

    /// <summary>
    /// Changes priority and category while the incident is open (support only), and recalculates both deadlines from
    /// when it was REPORTED under the policy that now applies (decision 6a, ADR-017). That can make it overdue at once.
    /// </summary>
    public void Triage(IncidentPriority priority, IncidentCategory category, SlaPolicy? policy, string note, IncidentActor actor,
        TimeProvider clock)
    {
        RequireSupport(actor, "triage incidents");
        RequireStatus("triage", IncidentStatus.New, IncidentStatus.Assigned, IncidentStatus.InProgress);
        if (policy is not null && policy.Priority != priority)
            throw new ArgumentException("Pass the policy chosen for this priority.", nameof(policy));
        if (!category.IsActive && category.Id != CategoryId)
            throw new DomainRuleViolationException("incident.category_inactive", $"Category '{category.Name}' is no longer in use.");
        if (priority == Priority && category.Id == CategoryId)
            throw new DomainRuleViolationException("incident.triage_unchanged", "Priority and category are already set to these values.");

        var text = Note(note, "triage note");
        var change = $"Triaged: {Priority} → {priority}" + (category.Id == CategoryId ? "" : $", category → {category.Name}");
        var deadlines = policy?.DeadlinesFrom(CreatedAtUtc);
        Priority = priority;
        CategoryId = category.Id;
        SlaPolicyId = policy?.Id;
        ResponseDueAtUtc = deadlines?.ResponseDueAtUtc;
        ResolutionDueAtUtc = deadlines?.ResolutionDueAtUtc;
        var now = clock.GetUtcNow();
        UpdatedAtUtc = now;
        Record(Status, actor.UserId, now, $"{change}. {text}");
    }

    /// <summary>A comment by anyone who can see the incident; not once it's Closed (decision 6a). Append-only.</summary>
    public IncidentComment Comment(string body, IncidentActor author, TimeProvider clock)
    {
        if (Status == IncidentStatus.Closed)
            throw new DomainRuleViolationException("incident.closed", "This incident is closed; raise a new one instead.");
        var comment = new IncidentComment(Id, author.UserId, Text(body, 1, IncidentComment.BodyMaxLength, "incident.comment_invalid", "comment"),
            clock.GetUtcNow());
        _comments.Add(comment);
        return comment;
    }

    private void Move(IncidentStatus to, IncidentActor actor, DateTimeOffset at, string? note)
    {
        var from = Status;
        Status = to;
        UpdatedAtUtc = at;
        Record(from, actor.UserId, at, note);
    }

    private void RequireStatus(string action, params IncidentStatus[] allowed)
    {
        if (!allowed.Contains(Status))
            throw new DomainRuleViolationException("incident.invalid_transition", $"An incident that is {Status} can't be {Past(action)}.");
    }

    private static string Past(string action) => action switch
    {
        "start" => "started",
        "assign" => "assigned",
        "triage" => "triaged",
        _ => $"{action}d",
    };

    private static void RequireSupport(IncidentActor actor, string what)
    {
        if (!actor.IsSupport && !actor.IsAdmin)
            throw new DomainForbiddenException("incident.support_only", $"Only support agents and admins can {what}.");
    }

    private void RequireAssignee(IncidentActor actor, string action)
    {
        if (actor.UserId != AssigneeId && !actor.IsAdmin)
            throw new DomainForbiddenException("incident.not_assignee", $"Only the assignee (or an admin) can {action} this incident.");
    }

    private void RequireReporterOrSupport(IncidentActor actor, string action)
    {
        if (actor.UserId != ReportedBy && !actor.IsSupport && !actor.IsAdmin)
            throw new DomainForbiddenException("incident.not_allowed", $"Only the reporter or support can {action} this incident.");
    }

    private static string Note(string? note, string what) =>
        Text(note, 1, IncidentStatusChange.NoteMaxLength, "incident.note_required", what);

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

/// <summary>
/// Who is acting, as the domain needs it: their user id, whether they are support (the SupportAgent role) and whether
/// they are an Admin. Built from the token by the Application layer.
/// </summary>
public sealed record IncidentActor(Guid UserId, bool IsSupport, bool IsAdmin);

/// <summary>Another module's record an incident is about (ADR-008).</summary>
public sealed record IncidentSource(string Module, string Reference);

/// <summary>One change of assignee. Append-only.</summary>
public sealed class IncidentAssignmentChange
{
    private IncidentAssignmentChange()
    {
    }

    internal IncidentAssignmentChange(Guid incidentId, Guid? previousAssigneeId, Guid newAssigneeId, Guid actorId, DateTimeOffset occurredAtUtc)
    {
        IncidentId = incidentId;
        PreviousAssigneeId = previousAssigneeId;
        NewAssigneeId = newAssigneeId;
        ActorId = actorId;
        OccurredAtUtc = occurredAtUtc;
    }

    public long Id { get; private set; }
    public Guid IncidentId { get; private set; }
    public Guid? PreviousAssigneeId { get; private set; }
    public Guid NewAssigneeId { get; private set; }
    public Guid ActorId { get; private set; }
    public DateTimeOffset OccurredAtUtc { get; private set; }
}

/// <summary>A comment on an incident. Append-only: no edits, no deletes.</summary>
public sealed class IncidentComment
{
    public const int BodyMaxLength = 4000;

    private IncidentComment()
    {
        Body = string.Empty;
    }

    internal IncidentComment(Guid incidentId, Guid authorId, string body, DateTimeOffset createdAtUtc)
    {
        IncidentId = incidentId;
        AuthorId = authorId;
        Body = body;
        CreatedAtUtc = createdAtUtc;
    }

    public long Id { get; private set; }
    public Guid IncidentId { get; private set; }
    public Guid AuthorId { get; private set; }
    public string Body { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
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
