using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.Core.Domain;

namespace ForgeSuite.Modules.Core.Application;

/// <summary>Creates an AppUser before their first login, so positions can be assigned in advance (ADR-009).</summary>
public sealed record PreProvisionUserCommand(string ExternalSubjectId, string DisplayName, string? Email);

public sealed class PreProvisionUser(IOrganizationStore store, TimeProvider clock)
{
    public async Task<AppUser> HandleAsync(PreProvisionUserCommand command, CancellationToken cancellationToken)
    {
        var subject = command.ExternalSubjectId.Trim();
        if (await store.SubjectExistsAsync(subject, cancellationToken))
            throw new DomainRuleViolationException("user.exists", $"A user with subject '{subject}' already exists.");

        var user = AppUser.PreProvision(subject, command.DisplayName.Trim(), command.Email?.Trim(), clock);
        store.Add(user);
        await store.SaveChangesAsync(cancellationToken);
        return user;
    }
}

/// <summary>
/// An admin moves an account through its lifecycle (ADR-012). If-Match is optional, as for other actions (ADR-004):
/// the state machine already refuses a repeated decision, and two admins deciding at the same moment are caught by
/// the StatusVersion concurrency token (409 concurrency.conflict).
/// </summary>
public sealed class ChangeUserStatus(IOrganizationStore store, ICurrentUser currentUser, TimeProvider clock)
{
    /// <summary>
    /// Approve, optionally assigning <paramref name="positionId"/> in the same save, so the account is never Active
    /// without the position the admin meant to give it (a failed assignment leaves it Pending).
    /// </summary>
    public async Task<AppUser> ApproveAsync(Guid id, int? positionId, IfMatch? ifMatch, CancellationToken cancellationToken)
    {
        var (user, me) = await LoadAsync(id, ifMatch, cancellationToken);
        user.Approve(me, clock);

        if (positionId is { } requested)
        {
            var position = await store.RequirePositionAsync(requested, cancellationToken);
            var assignments = await store.GetUserAssignmentsAsync(user.Id, cancellationToken);
            store.Add(assignments.Assign(position, makePrimary: false, clock).Added);
        }

        await store.SaveChangesAsync(cancellationToken);
        return user;
    }

    public Task<AppUser> RejectAsync(Guid id, string? reason, IfMatch? ifMatch, CancellationToken cancellationToken) =>
        ChangeAsync(id, ifMatch, (user, me) => user.Reject(me, reason, clock), cancellationToken);

    public Task<AppUser> DeactivateAsync(Guid id, string? reason, IfMatch? ifMatch, CancellationToken cancellationToken) =>
        ChangeAsync(id, ifMatch, (user, me) => user.Deactivate(me, reason, clock), cancellationToken);

    public Task<AppUser> ReactivateAsync(Guid id, IfMatch? ifMatch, CancellationToken cancellationToken) =>
        ChangeAsync(id, ifMatch, (user, me) => user.Reactivate(me, clock), cancellationToken);

    private async Task<AppUser> ChangeAsync(Guid id, IfMatch? ifMatch, Action<AppUser, Guid> change, CancellationToken cancellationToken)
    {
        var (user, me) = await LoadAsync(id, ifMatch, cancellationToken);
        change(user, me);
        await store.SaveChangesAsync(cancellationToken);
        return user;
    }

    private async Task<(AppUser User, Guid Me)> LoadAsync(Guid id, IfMatch? ifMatch, CancellationToken cancellationToken)
    {
        var user = await store.FindUserAsync(id, cancellationToken)
            ?? throw new DomainNotFoundException("user.not_found", $"User {id} doesn't exist.");
        if (ifMatch is not null && !ifMatch.Matches(EntityTag.Format(user.StatusVersion)))
            throw new DomainPreconditionFailedException("concurrency.stale",
                "The account has changed since you read it. Reload it (GET returns the current ETag) and try again.");

        return (user, await currentUser.GetUserIdAsync(cancellationToken));
    }
}
