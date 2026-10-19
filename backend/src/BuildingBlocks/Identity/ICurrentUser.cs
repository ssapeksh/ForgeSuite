namespace ForgeSuite.BuildingBlocks.Identity;

/// <summary>
/// The authenticated caller, as modules see it (ADR-001). Modules never read token claims or
/// the core schema directly; the Core module implements this.
/// </summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    bool IsInRole(string role);

    /// <summary>
    /// The caller's internal ForgeSuite user ID (core.AppUsers.Id). The user's profile is created
    /// on first use, so this may touch the database. Throws if the caller is not authenticated.
    /// </summary>
    Task<Guid> GetUserIdAsync(CancellationToken cancellationToken = default);
}
