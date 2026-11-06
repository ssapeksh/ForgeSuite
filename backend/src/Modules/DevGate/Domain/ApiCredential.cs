using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.Modules.DevGate.Domain;

public enum CredentialStatus
{
    Active,

    /// <summary>Replaced by a rotation and still accepted until its grace period ends.</summary>
    Retiring,

    Expired,
    Revoked,
}

/// <summary>
/// One API key (ADR-006). The plaintext exists only in the response that issues it; the row holds its public id, the
/// HMAC of its secret and a 4-character hint. Revoked or expired keys stay, for the audit and the usage history.
/// </summary>
public sealed class ApiCredential
{
    public const int RevokeReasonMaxLength = 200;

    private ApiCredential()
    {
        KeyId = string.Empty;
        SecretHash = [];
        Hint = string.Empty;
    }

    public Guid Id { get; private set; }
    public Guid ApiClientId { get; private set; }
    public string KeyId { get; private set; }
    public byte[] SecretHash { get; private set; }
    public string Hint { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset? ExpiresAtUtc { get; private set; }
    public DateTimeOffset? RevokedAtUtc { get; private set; }
    public Guid? RevokedBy { get; private set; }
    public string? RevokeReason { get; private set; }
    public Guid? ReplacedByCredentialId { get; private set; }
    public DateTimeOffset? LastUsedAtUtc { get; private set; }

    /// <summary>A new key for <paramref name="clientId"/> from <paramref name="key"/> (generated with the pepper).</summary>
    public static ApiCredential Issue(Guid clientId, GeneratedKey key, DateTimeOffset? expiresAtUtc, Guid createdBy, DateTimeOffset now)
    {
        if (expiresAtUtc <= now)
            throw new DomainValidationException("key.expiry_invalid", "The expiry must be in the future.");
        return new ApiCredential
        {
            Id = Guid.NewGuid(),
            ApiClientId = clientId,
            KeyId = key.KeyId,
            SecretHash = key.SecretHash,
            Hint = key.Hint,
            CreatedAtUtc = now,
            CreatedBy = createdBy,
            ExpiresAtUtc = expiresAtUtc,
        };
    }

    /// <summary>Accepted at <paramref name="now"/>: not revoked and not past its expiry (a retiring key until its grace ends).</summary>
    public bool IsUsableAt(DateTimeOffset now) => RevokedAtUtc is null && (ExpiresAtUtc is null || ExpiresAtUtc > now);

    public CredentialStatus StatusAt(DateTimeOffset now) =>
        RevokedAtUtc is not null ? CredentialStatus.Revoked
        : ExpiresAtUtc <= now ? CredentialStatus.Expired
        : ReplacedByCredentialId is not null ? CredentialStatus.Retiring
        : CredentialStatus.Active;

    /// <summary>Stops the key now. Already revoked: 409.</summary>
    public void Revoke(Guid actorId, string? reason, DateTimeOffset now)
    {
        if (RevokedAtUtc is not null)
            throw new DomainRuleViolationException("key.already_revoked", "This key has already been revoked.");
        var text = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (text?.Length > RevokeReasonMaxLength)
            throw new DomainValidationException("key.reason_invalid", $"Keep the reason to {RevokeReasonMaxLength} characters.");
        (RevokedAtUtc, RevokedBy, RevokeReason) = (now, actorId, text);
    }

    /// <summary>
    /// Rotation (Phase 4 decision 3a): <paramref name="replacement"/> takes over, and this key keeps working for
    /// <paramref name="grace"/> (or until its own expiry, if that comes first) so callers can switch without an outage.
    /// Only a usable, not already rotated key can be rotated.
    /// </summary>
    public void RotateTo(ApiCredential replacement, TimeSpan grace, DateTimeOffset now)
    {
        if (!IsUsableAt(now))
            throw new DomainRuleViolationException("key.not_usable", "Only a key that still works can be rotated. Issue a new one instead.");
        if (ReplacedByCredentialId is not null)
            throw new DomainRuleViolationException("key.already_rotated", "This key has already been rotated.");
        if (replacement.ApiClientId != ApiClientId)
            throw new ArgumentException("The replacement belongs to another client.", nameof(replacement));

        ReplacedByCredentialId = replacement.Id;
        var graceEnds = now + grace;
        ExpiresAtUtc = ExpiresAtUtc is { } own && own < graceEnds ? own : graceEnds;
    }
}
