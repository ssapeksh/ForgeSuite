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

    public Guid Id { get; private set; }

    /// <summary>The token's "sub" claim: unique per identity provider.</summary>
    public string ExternalSubjectId { get; private set; }

    public string DisplayName { get; private set; }
    public string? Email { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? LastSeenAtUtc { get; private set; }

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
