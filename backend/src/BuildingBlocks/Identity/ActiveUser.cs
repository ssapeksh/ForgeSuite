using Microsoft.AspNetCore.Authorization;

namespace ForgeSuite.BuildingBlocks.Identity;

/// <summary>Named authorization policies.</summary>
public static class Policies
{
    /// <summary>
    /// Signed in, and the account is Active (ADR-012). The host applies it to every controller endpoint and makes it
    /// the default and fallback policy, so a new endpoint is gated without anyone remembering to.
    /// </summary>
    public const string ActiveUser = "ActiveUser";
}

/// <summary>
/// "The caller's ForgeSuite account must be Active." A token proves who someone is; this proves an admin let them in.
/// The Core module, which owns accounts, supplies the handler.
/// </summary>
public sealed class ActiveUserRequirement : IAuthorizationRequirement
{
    public static AuthorizationPolicy Policy { get; } = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .AddRequirements(new ActiveUserRequirement())
        .Build();
}

/// <summary>
/// Lets a signed-in user whose account isn't Active (pending, rejected, deactivated) call this endpoint.
/// Meant for the very few endpoints such a user needs, e.g. reading their own profile and status.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class AllowInactiveUserAttribute : Attribute;
