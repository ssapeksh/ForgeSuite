using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.Modules.Core.Domain;

/// <summary>
/// The local profile of an authenticated user (ADR-001). The identity provider owns the login;
/// ForgeSuite owns this row and its internal <see cref="Id"/>, which every module stores.
/// It also owns the account's approval <see cref="Status"/> (ADR-012): the provider says who someone is,
/// ForgeSuite decides whether they may work here.
/// </summary>
public sealed class AppUser
{
    // Writing LastSeenAtUtc on every request would turn every read into a write; once in a while is enough.
    public static readonly TimeSpan LastSeenResolution = TimeSpan.FromMinutes(15);

    public const int ReasonMaxLength = 500;

    private AppUser()
    {
        ExternalSubjectId = string.Empty;
        DisplayName = string.Empty;
    }

    private AppUser(string externalSubjectId, string displayName, string? email, UserStatus status, TimeProvider clock)
    {
        Id = Guid.NewGuid();
        ExternalSubjectId = externalSubjectId;
        DisplayName = displayName;
        Email = email;
        Status = status;
        CreatedAtUtc = clock.GetUtcNow();
        LastSeenAtUtc = CreatedAtUtc;
    }

    /// <summary>
    /// Creates the profile on a user's first authenticated request (just-in-time provisioning). Anyone can register
    /// with the identity provider, so the account starts <see cref="UserStatus.Pending"/>, unless the provider already
    /// vouches for them as an admin: someone has to be able to approve the first users.
    /// </summary>
    public static AppUser FirstSignIn(string externalSubjectId, string displayName, string? email, bool isAdmin, TimeProvider clock) =>
        new(externalSubjectId, displayName, email, isAdmin ? UserStatus.Active : UserStatus.Pending, clock);

    /// <summary>
    /// Creates a user before their first login (ADR-009), so an admin can assign positions in advance.
    /// An admin created it, so it starts Active. LastSeenAtUtc stays null until they actually sign in.
    /// </summary>
    public static AppUser PreProvision(string externalSubjectId, string displayName, string? email, TimeProvider clock) =>
        new(externalSubjectId, displayName, email, UserStatus.Active, clock) { LastSeenAtUtc = null };

    public Guid Id { get; private set; }

    /// <summary>The token's "sub" claim: unique per identity provider.</summary>
    public string ExternalSubjectId { get; private set; }

    public string DisplayName { get; private set; }
    public string? Email { get; private set; }
    public UserStatus Status { get; private set; }

    /// <summary>The admin who made the last status change; null while the account has its starting status.</summary>
    public Guid? StatusChangedBy { get; private set; }

    public DateTimeOffset? StatusChangedAtUtc { get; private set; }

    /// <summary>Why the account was rejected or deactivated; cleared when it becomes Active again.</summary>
    public string? StatusReason { get; private set; }

    /// <summary>
    /// Goes up by one with every status change. It is the concurrency token for this row (ADR-012) instead of a
    /// rowversion, because a rowversion would also change whenever <see cref="LastSeenAtUtc"/> is written, and an
    /// admin approving a user who is merely signed in shouldn't get "someone changed this".
    /// </summary>
    public int StatusVersion { get; private set; }

    public bool IsActive => Status == UserStatus.Active;

    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? LastSeenAtUtc { get; private set; }

    /// <summary>Pending or Rejected → Active. An admin may change their mind about a rejection.</summary>
    public void Approve(Guid adminId, TimeProvider clock) =>
        ChangeStatus(UserStatus.Active, adminId, reason: null, clock, "approved", UserStatus.Pending, UserStatus.Rejected);

    /// <summary>Pending → Rejected. A reason is required, so the decision can be explained later.</summary>
    public void Reject(Guid adminId, string? reason, TimeProvider clock) =>
        ChangeStatus(UserStatus.Rejected, adminId, RequireReason(reason), clock, "rejected", UserStatus.Pending);

    /// <summary>Active → Deactivated. A reason is required. Their positions stay assigned but stop receiving approvals.</summary>
    public void Deactivate(Guid adminId, string? reason, TimeProvider clock) =>
        ChangeStatus(UserStatus.Deactivated, adminId, RequireReason(reason), clock, "deactivated", UserStatus.Active);

    /// <summary>Deactivated → Active.</summary>
    public void Reactivate(Guid adminId, TimeProvider clock) =>
        ChangeStatus(UserStatus.Active, adminId, reason: null, clock, "reactivated", UserStatus.Deactivated);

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

    private void ChangeStatus(UserStatus to, Guid adminId, string? reason, TimeProvider clock, string verb, params UserStatus[] allowedFrom)
    {
        // Checked first: an admin locking themselves out (possibly the last admin) is never what they meant.
        if (adminId == Id)
            throw new DomainForbiddenException("user.self_action", "You can't change the status of your own account.");
        if (!allowedFrom.Contains(Status))
            throw new DomainRuleViolationException("user.invalid_transition",
                $"A {Status} account can't be {verb}; that needs a {string.Join(" or ", allowedFrom)} account.");

        Status = to;
        StatusReason = reason;
        StatusChangedBy = adminId;
        StatusChangedAtUtc = clock.GetUtcNow();
        StatusVersion++;
    }

    private static string RequireReason(string? reason) =>
        string.IsNullOrWhiteSpace(reason)
            ? throw new DomainValidationException("user.reason_required", "Give a reason; the user and other admins will see it.")
            : reason.Trim();
}
