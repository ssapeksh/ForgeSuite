namespace ForgeSuite.Modules.Core.Domain;

/// <summary>
/// The local profile of an authenticated user (ADR-001). The identity provider owns the login;
/// ForgeSuite owns this row and its internal <see cref="Id"/>, which every module stores.
/// </summary>
public sealed class AppUser
{
    // Writing LastSeenAtUtc on every request would turn every read into a write; once in a while is enough.
    public static readonly TimeSpan LastSeenResolution = TimeSpan.FromMinutes(15);

    private AppUser()
    {
        ExternalSubjectId = string.Empty;
        DisplayName = string.Empty;
    }

    public AppUser(string externalSubjectId, string displayName, string? email, TimeProvider clock)
    {
        Id = Guid.NewGuid();
        ExternalSubjectId = externalSubjectId;
        DisplayName = displayName;
        Email = email;
        IsActive = true;
        CreatedAtUtc = clock.GetUtcNow();
        LastSeenAtUtc = CreatedAtUtc;
    }

    /// <summary>
    /// Creates a user before their first login (ADR-009), so an admin can assign positions in advance.
    /// LastSeenAtUtc stays null until they actually sign in.
    /// </summary>
    public static AppUser PreProvision(string externalSubjectId, string displayName, string? email, TimeProvider clock)
    {
        var user = new AppUser(externalSubjectId, displayName, email, clock);
        user.LastSeenAtUtc = null;
        return user;
    }

    public Guid Id { get; private set; }

    /// <summary>The token's "sub" claim: unique per identity provider.</summary>
    public string ExternalSubjectId { get; private set; }

    public string DisplayName { get; private set; }
    public string? Email { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? LastSeenAtUtc { get; private set; }

    /// <summary>
    /// Points this profile at a new identity-provider subject, keeping its internal <see cref="Id"/> and so every
    /// assignment, request and history entry that refers to it. ADR-001 planned for exactly this when the
    /// provider changes (dev tokens → Keycloak, ADR-011): only ExternalSubjectId needs remapping.
    /// </summary>
    public void RelinkTo(string externalSubjectId)
    {
        if (string.IsNullOrWhiteSpace(externalSubjectId))
            throw new ArgumentException("A subject is required.", nameof(externalSubjectId));
        ExternalSubjectId = externalSubjectId.Trim();
    }

    /// <summary>Records activity; returns true when the row actually changed and needs saving.</summary>
    public bool MarkSeen(TimeProvider clock)
    {
        var now = clock.GetUtcNow();
        if (LastSeenAtUtc is { } lastSeen && now - lastSeen < LastSeenResolution)
            return false;

        LastSeenAtUtc = now;
        return true;
    }
}
