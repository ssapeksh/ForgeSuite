namespace ForgeSuite.Modules.Core.Domain;

/// <summary>
/// Where an account is in its lifecycle (ADR-012). Only <see cref="Active"/> users may use the API;
/// the others can still read their own profile (GET /api/users/me).
/// <code>
/// Pending ──approve──► Active ◄──reactivate── Deactivated
///    │                   ▲  └────deactivate────►
///    └──reject──► Rejected ──approve──┘
/// </code>
/// </summary>
public enum UserStatus
{
    /// <summary>Signed up and signed in, waiting for an admin to approve the account.</summary>
    Pending,

    Active,

    /// <summary>An admin turned the registration down. They can still approve it later.</summary>
    Rejected,

    /// <summary>Was active; an admin switched the account off (e.g. the person left).</summary>
    Deactivated,
}
