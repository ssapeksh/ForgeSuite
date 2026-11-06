namespace ForgeSuite.Modules.DevGate.Domain;

/// <summary>
/// Why a presented key was refused. Only the logs see this (with the key id, never the secret): every refusal answers
/// the caller with the same 401 (decision 3a), so a stolen key's holder learns nothing about its state.
/// </summary>
public enum KeyRefusal
{
    /// <summary>Not <c>fsk_{keyId}_{secret}</c>, or more than one X-Api-Key header.</summary>
    Malformed,

    /// <summary>A key in the query string: refused with 400 (it is in URLs, so in logs, already).</summary>
    InQuery,

    UnknownKey,
    WrongSecret,
    Revoked,

    /// <summary>Past its expiry, which for a rotated key is the end of its grace period.</summary>
    Expired,

    ClientInactive,

    /// <summary>The client has no active plan, so no rate limit to apply: fail closed (shouldn't happen, DB design §9).</summary>
    NoPlan,
}

/// <summary>Deciding whether a presented key may be used now (ADR-006, ADR-018).</summary>
public static class ApiKeyCheck
{
    /// <summary>
    /// Null when the key is accepted. The secret is checked first, in constant time, so the key's state (revoked,
    /// expired) is only ever logged for someone who actually holds the key, not for anyone who knows a key id.
    /// </summary>
    public static KeyRefusal? Check(ApiCredential? credential, bool clientIsActive, bool hasPlan, string secret, string pepper,
        DateTimeOffset now)
    {
        if (credential is null)
            return KeyRefusal.UnknownKey;
        if (!ApiKeyFormat.Verify(secret, credential.SecretHash, pepper))
            return KeyRefusal.WrongSecret;
        if (credential.RevokedAtUtc is not null)
            return KeyRefusal.Revoked;
        if (!credential.IsUsableAt(now))
            return KeyRefusal.Expired;
        if (!clientIsActive)
            return KeyRefusal.ClientInactive;
        return hasPlan ? null : KeyRefusal.NoPlan;
    }
}
