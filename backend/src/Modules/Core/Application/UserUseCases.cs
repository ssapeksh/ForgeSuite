using ForgeSuite.BuildingBlocks.Domain;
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
