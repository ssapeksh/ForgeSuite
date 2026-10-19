using System.Security.Claims;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.Core.Domain;
using ForgeSuite.Modules.Core.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.Core.Infrastructure.Identity;

/// <summary>
/// Resolves the token's "sub" claim to the internal AppUser ID, creating the AppUser on first use
/// (just-in-time provisioning, ADR-001). Scoped: the ID is looked up at most once per request.
/// </summary>
internal sealed class CurrentUser(IHttpContextAccessor httpContextAccessor, CoreDbContext dbContext, TimeProvider clock)
    : ICurrentUser
{
    private Guid? _userId;

    private ClaimsPrincipal? Principal => httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public bool IsInRole(string role) => Principal?.IsInRole(role) == true;

    public async Task<Guid> GetUserIdAsync(CancellationToken cancellationToken = default)
    {
        if (_userId is { } cached)
            return cached;

        var principal = IsAuthenticated ? Principal! : throw new InvalidOperationException("The caller is not authenticated.");
        var subject = principal.FindFirstValue(ClaimNames.Subject)
            ?? throw new InvalidOperationException("The token has no 'sub' claim.");

        var user = await dbContext.AppUsers.SingleOrDefaultAsync(x => x.ExternalSubjectId == subject, cancellationToken);
        if (user is null)
        {
            user = await ProvisionAsync(principal, subject, cancellationToken);
        }
        else if (user.MarkSeen(clock))
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        _userId = user.Id;
        return user.Id;
    }

    private async Task<AppUser> ProvisionAsync(ClaimsPrincipal principal, string subject, CancellationToken cancellationToken)
    {
        var displayName = principal.FindFirstValue(ClaimNames.Name)
            ?? principal.FindFirstValue(ClaimNames.PreferredUsername)
            ?? principal.FindFirstValue(ClaimNames.UniqueName)
            ?? subject;
        var user = new AppUser(subject, displayName, principal.FindFirstValue(ClaimNames.Email), clock);

        dbContext.AppUsers.Add(user);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return user;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Two first requests from the same user raced, and the other one inserted the row first.
            // The unique index on ExternalSubjectId rejected ours, so use theirs.
            dbContext.Entry(user).State = EntityState.Detached;
            return await dbContext.AppUsers.SingleAsync(x => x.ExternalSubjectId == subject, cancellationToken);
        }
    }
}
