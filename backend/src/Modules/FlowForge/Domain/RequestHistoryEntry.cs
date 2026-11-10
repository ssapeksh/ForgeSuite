using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.Modules.FlowForge.Domain;

/// <summary>What happened to a request. Stored as text in RequestHistory.Action.</summary>
public enum RequestAction
{
    Created = 0,
    Updated = 1,
    Submitted = 2,

    /// <summary>A step was approved and the next one is now pending.</summary>
    StepApproved = 3,

    /// <summary>The last step was approved: the request is Approved.</summary>
    Approved = 4,

    Rejected = 5
}

/// <summary>
/// One line of a request's audit trail (DB design: RequestHistory). Written by the request itself in the same
/// SaveChanges as the change it describes, so history and state can't disagree. Append-only: nothing updates or
/// deletes an entry.
/// </summary>
public sealed class RequestHistoryEntry
{
    public const int MaxTextLength = 1000;

    private RequestHistoryEntry()
    {
    }

    internal RequestHistoryEntry(RequestAction action, RequestStatus? fromStatus, RequestStatus toStatus, Guid actorId,
        DateTimeOffset occurredAtUtc, int? stepNumber = null, string? comment = null, string? details = null)
    {
        Action = action;
        FromStatus = fromStatus;
        ToStatus = toStatus;
        ActorId = actorId;
        OccurredAtUtc = occurredAtUtc;
        StepNumber = stepNumber;
        Comment = comment;
        Details = details;
    }

    /// <summary>
    /// Adds to the details of an entry the request has just recorded and not yet saved, e.g. what the decision did to
    /// stock (ADR-008). History is append-only once saved; the aggregate only ever calls this on its own new entries.
    /// </summary>
    internal void AddDetails(string text) => Details = Details is null ? text : $"{Details} {text}";

    public long Id { get; private set; }
    public Guid BusinessRequestId { get; private set; }
    public RequestAction Action { get; private set; }

    /// <summary>Null for Created.</summary>
    public RequestStatus? FromStatus { get; private set; }

    public RequestStatus ToStatus { get; private set; }

    /// <summary>For step decisions: which step.</summary>
    public int? StepNumber { get; private set; }

    public Guid ActorId { get; private set; }

    /// <summary>What the person said (decision comment).</summary>
    public string? Comment { get; private set; }

    /// <summary>What the system adds, e.g. which flow routed it.</summary>
    public string? Details { get; private set; }

    public DateTimeOffset OccurredAtUtc { get; private set; }
}

/// <summary>Rules for decision comments: trimmed, blank means none, at most 1000 characters, required on reject.</summary>
public static class DecisionComment
{
    public static string? Normalize(string? comment, bool required)
    {
        var trimmed = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        if (trimmed is null && required)
            throw new DomainValidationException("request.comment_required", "Say why: a comment is required to reject a request.");
        if (trimmed is { Length: > RequestHistoryEntry.MaxTextLength })
            throw new DomainValidationException("request.comment_too_long", $"A comment can be at most {RequestHistoryEntry.MaxTextLength} characters.");
        return trimmed;
    }
}
