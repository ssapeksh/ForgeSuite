using System.Security.Claims;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.Core.Domain;
using ForgeSuite.Modules.Core.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ForgeSuite.Modules.Core.Infrastructure.Identity;

/// <summary>
/// Resolves the token's "sub" claim to the internal AppUser, creating it on first use (just-in-time provisioning,
/// ADR-001). Scoped: the account is looked up at most once per request, and the active-user gate (ADR-012) and the
/// use cases share that one lookup. The caller's row is read without tracking, so a use case's SaveChanges never
/// writes it by accident.
/// </summary>
internal sealed class CurrentUser(
    IHttpContextAccessor httpContextAccessor, CoreDbContext dbContext, TimeProvider clock, ILogger<CurrentUser> logger)
    : ICurrentUser
{
    private (Guid Id, UserStatus Status)? _caller;

    private ClaimsPrincipal? Principal => httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public bool IsInRole(string role) => Principal?.IsInRole(role) == true;

    public async Task<Guid> GetUserIdAsync(CancellationToken cancellationToken = default) =>
        (await GetCallerAsync(cancellationToken)).Id;

    /// <summary>The caller's account status, for the active-user gate.</summary>
    public async Task<UserStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
        (await GetCallerAsync(cancellationToken)).Status;

    private async Task<(Guid Id, UserStatus Status)> GetCallerAsync(CancellationToken cancellationToken)
    {
        if (_caller is { } cached)
            return cached;

        var principal = IsAuthenticated ? Principal! : throw new InvalidOperationException("The caller is not authenticated.");
        var subject = principal.FindFirstValue(ClaimNames.Subject)
            ?? throw new InvalidOperationException("The token has no 'sub' claim.");

        var user = await dbContext.AppUsers.AsNoTracking().SingleOrDefaultAsync(x => x.ExternalSubjectId == subject, cancellationToken)
            ?? await ProvisionAsync(principal, subject, cancellationToken);

        if (user.MarkSeen(clock))
        {
            // One column, straight to SQL: no concurrency token in the WHERE, so signing in never collides with an
            // admin changing the account at the same moment, and it doesn't change the account's ETag.
            var lastSeen = user.LastSeenAtUtc;
            await dbContext.AppUsers.Where(x => x.Id == user.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.LastSeenAtUtc, lastSeen), cancellationToken);
        }

        _caller = (user.Id, user.Status);
        return _caller.Value;
    }

    private async Task<AppUser> ProvisionAsync(ClaimsPrincipal principal, string subject, CancellationToken cancellationToken)
    {
        var displayName = principal.FindFirstValue(ClaimNames.Name)
            ?? principal.FindFirstValue(ClaimNames.PreferredUsername)
            ?? principal.FindFirstValue(ClaimNames.UniqueName)
            ?? subject;
        var email = principal.FindFirstValue(ClaimNames.Email);
        var isAdmin = principal.IsInRole(Roles.Admin);

        while (true)
        {
            var user = AppUser.FirstSignIn(subject, displayName, email, isAdmin, clock);
            dbContext.AppUsers.Add(user);
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                return user;
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
            {
                dbContext.Entry(user).State = EntityState.Detached;

                // Two first requests from the same user raced, and the other one inserted the row first.
                if (await dbContext.AppUsers.AsNoTracking().SingleOrDefaultAsync(x => x.ExternalSubjectId == subject, cancellationToken)
                    is { } existing)
                    return existing;

                // ISSUE-027: not our subject, so the email belongs to another account (e.g. someone pre-provisioned with
                // it, who then registered separately). Never link accounts by email; that's how accounts get taken
                // over. Create this one without the email; it starts Pending, so an admin sees it and decides.
                if (email is null)
                    throw;
                logger.LogWarning("New user {Subject} signed in with an email that another account already uses; created without it.", subject);
                email = null;
            }
        }
    }
}
