using ForgeSuite.Modules.DevGate.Domain;

namespace ForgeSuite.Modules.DevGate.Application;

/// <summary>A client's rate limit, from its active plan's policy (DB design M14).</summary>
public sealed record RateLimitSpec(int PolicyId, RateLimitAlgorithm Algorithm, int PermitLimit, int WindowSeconds);

/// <summary>
/// Who is calling with an accepted API key: set as a request feature by the key handler, read by the rate limiter (to
/// pick the client's counter) and by whoami. Nothing secret: the key appears as its id and hint.
/// </summary>
public sealed record ExternalCaller(
    Guid ClientId,
    string ClientName,
    Guid CredentialId,
    string KeyId,
    string KeyHint,
    DateTimeOffset? KeyExpiresAtUtc,
    IReadOnlyList<string> Scopes,
    string PlanCode,
    RateLimitSpec RateLimit);
