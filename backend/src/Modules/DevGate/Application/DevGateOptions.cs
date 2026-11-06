using ForgeSuite.Modules.DevGate.Domain;

namespace ForgeSuite.Modules.DevGate.Application;

/// <summary>DevGate settings (section "DevGate"). The pepper is a secret: User Secrets in Development, an environment variable elsewhere.</summary>
public sealed class DevGateOptions
{
    public const string Section = "DevGate";

    /// <summary>
    /// Development only, when no pepper is configured: keys still work locally, and the API says so at startup.
    /// Never used outside Development (startup fails instead, ADR-006).
    /// </summary>
    public const string DevelopmentPepper = "forgesuite-development-only-pepper-not-for-real-keys";

    /// <summary>The server-side key for HMAC-SHA256 of every API key secret; at least 32 characters.</summary>
    public string? KeyPepper { get; set; }

    public int DefaultKeyLifetimeDays { get; set; } = 365;
    public int MaxKeyLifetimeDays { get; set; } = 730;
    public int DefaultRotationGraceHours { get; set; } = 24;
    public int MaxRotationGraceHours { get; set; } = 168;

    /// <summary>How long API usage records are kept before the purge job deletes them (P4-3 decision 7a).</summary>
    public int UsageRetentionDays { get; set; } = 90;

    public string Pepper => KeyPepper ?? throw new InvalidOperationException("DevGate:KeyPepper is not configured.");

    public bool HasValidPepper => KeyPepper is { Length: >= ApiKeyFormat.MinPepperLength };
}
