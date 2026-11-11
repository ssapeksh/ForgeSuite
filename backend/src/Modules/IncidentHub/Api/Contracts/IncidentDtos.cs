using System.ComponentModel.DataAnnotations;
using ForgeSuite.Modules.IncidentHub.Domain;

namespace ForgeSuite.Modules.IncidentHub.Api.Contracts;

// Validation attributes sit on the record parameters (ISSUE-001); the domain checks the same rules again.

/// <summary>Priority defaults to P3Medium: reporters often can't judge it, and support can change it (P3-1b).</summary>
public sealed record ReportIncidentDto(
    [Required, StringLength(Incident.TitleMaxLength, MinimumLength = Incident.TitleMinLength)] string Title,
    [Required, StringLength(Incident.DescriptionMaxLength, MinimumLength = 1)] string Description,
    [Range(1, int.MaxValue)] int CategoryId,
    IncidentPriority? Priority);

/// <summary>
/// One incident. The deadlines are a snapshot from when it was reported (null when no SLA policy applied);
/// <c>isOverdue</c> is worked out by the server at the moment of the read.
/// </summary>
public sealed record IncidentDto(
    Guid Id, string Number, string Title, string Description, int CategoryId, string CategoryName,
    IncidentPriority Priority, IncidentStatus Status, Guid ReportedBy, Guid? AssigneeId, int? SlaPolicyId,
    DateTimeOffset? ResponseDueAtUtc, DateTimeOffset? ResolutionDueAtUtc, DateTimeOffset? FirstRespondedAtUtc,
    DateTimeOffset? ResolvedAtUtc, DateTimeOffset? ClosedAtUtc, bool IsOverdue,
    DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc, string ETag)
{
    /// <summary>Display names (P3-3), filled in after the query from Core's directory; null if the user is unknown.</summary>
    public string? ReportedByName { get; init; }

    public string? AssigneeName { get; init; }

    /// <summary>
    /// Raised by another module (ADR-008): e.g. "flowforge.request" and the request's id, for a stock shortage that blocked
    /// its approval. Null for incidents people reported.
    /// </summary>
    public string? SourceModule { get; init; }

    public string? SourceReference { get; init; }
}

// ---------- Lifecycle (P3-1b) ----------

public sealed record AssignIncidentDto([Required] Guid? AssigneeId);

/// <summary>Resolve and reopen need a short note: what fixed it, or why it's back (ADR-017 decision 4a).</summary>
public sealed record IncidentNoteDto([Required, StringLength(IncidentStatusChange.NoteMaxLength, MinimumLength = 1)] string Note);

/// <summary>Priority and category together, with a note; deadlines are recalculated from the report time.</summary>
public sealed record TriageIncidentDto(
    [Required] IncidentPriority? Priority,
    [Range(1, int.MaxValue)] int CategoryId,
    [Required, StringLength(IncidentStatusChange.NoteMaxLength, MinimumLength = 1)] string Note);

public sealed record AddIncidentCommentDto([Required, StringLength(IncidentComment.BodyMaxLength, MinimumLength = 1)] string Body);

public sealed record IncidentCommentDto(long Id, Guid AuthorId, string Body, DateTimeOffset CreatedAtUtc)
{
    public string? AuthorName { get; init; }
}

public sealed record IncidentAssignmentChangeDto(Guid? PreviousAssigneeId, Guid NewAssigneeId, Guid ActorId, DateTimeOffset OccurredAtUtc)
{
    public string? PreviousAssigneeName { get; init; }
    public string? NewAssigneeName { get; init; }
    public string? ActorName { get; init; }
}

// ---------- Escalation (P3-2) ----------

public sealed record EscalateIncidentDto([Required, StringLength(300, MinimumLength = 1)] string Reason);

/// <summary>One recorded escalation stage. <c>targetPositionId</c> null means the support queue (no assignee).</summary>
public sealed record EscalationRecordDto(long Id, SlaTargetType TargetType, int Stage, DateTimeOffset? DueAtUtc, DateTimeOffset EscalatedAtUtc,
    EscalationTrigger TriggeredBy, Guid? ActorId, int? TargetPositionId, string Action)
{
    public string? ActorName { get; init; }
}

public sealed record IncidentStatusChangeDto(IncidentStatus? FromStatus, IncidentStatus ToStatus, Guid ActorId, string? Note, DateTimeOffset OccurredAtUtc)
{
    public string? ActorName { get; init; }
}

/// <summary>Someone incidents can be assigned to: a member of the support department (ADR-017 decision 3a).</summary>
public sealed record AssigneeDto(Guid UserId, string DisplayName, IReadOnlyList<string> PositionTitles);

public sealed record IncidentCategoryDto(int Id, string Code, string Name, bool IsActive);

public sealed record SlaPolicyDto(int Id, IncidentPriority Priority, int? CategoryId, int ResponseTargetMinutes, int ResolutionTargetMinutes,
    bool IsEnabled, DateTimeOffset EffectiveFromUtc);

public sealed record EscalationLevelDto(int Id, int Stage, string Name, int TriggerPercent, bool IsActive);
