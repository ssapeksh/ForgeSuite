namespace ForgeSuite.Modules.DevGate.Domain;

/// <summary>Administrative actions DevGate records (DB design §4), plus (de)activation.</summary>
public enum AdminAuditAction
{
    ClientCreated,
    ClientUpdated,
    ClientDeactivated,
    ClientReactivated,
    KeyIssued,
    KeyRevoked,
    KeyRotated,
    ScopesChanged,
    PlanChanged,
}

/// <summary>
/// Who did what to which client or key, when, in which request (DB design §7). Written in the same transaction as the
/// change. <see cref="Details"/> is JSON and never holds a secret: keys appear as their id and hint only. Append-only.
/// </summary>
public sealed class AdminAuditRecord
{
    public const int DetailsMaxLength = 2000;

    private AdminAuditRecord()
    {
        EntityType = string.Empty;
        EntityId = string.Empty;
        Details = string.Empty;
    }

    public AdminAuditRecord(AdminAuditAction action, string entityType, string entityId, Guid clientId, Guid actorId, string details,
        string? correlationId, DateTimeOffset occurredAtUtc)
    {
        Action = action;
        EntityType = entityType;
        EntityId = entityId;
        ApiClientId = clientId;
        ActorId = actorId;
        Details = details.Length > DetailsMaxLength ? details[..DetailsMaxLength] : details;
        CorrelationId = correlationId;
        OccurredAtUtc = occurredAtUtc;
    }

    public long Id { get; private set; }
    public AdminAuditAction Action { get; private set; }

    /// <summary>"ApiClient" or "ApiCredential".</summary>
    public string EntityType { get; private set; }

    public string EntityId { get; private set; }

    /// <summary>The client it concerns, for "this client's audit trail" (not in the original diagram).</summary>
    public Guid ApiClientId { get; private set; }

    public Guid ActorId { get; private set; }
    public string Details { get; private set; }
    public string? CorrelationId { get; private set; }
    public DateTimeOffset OccurredAtUtc { get; private set; }
}
