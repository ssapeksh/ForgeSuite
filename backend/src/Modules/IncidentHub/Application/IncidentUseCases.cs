using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.IncidentHub.Domain;

namespace ForgeSuite.Modules.IncidentHub.Application;

/// <summary>What the use cases need from persistence; implemented in Infrastructure.</summary>
public interface IIncidentStore
{
    Task<IncidentCategory?> FindCategoryAsync(int categoryId, CancellationToken cancellationToken);

    /// <summary>Every policy for <paramref name="priority"/>, enabled or not; <see cref="SlaPolicy.Choose"/> decides.</summary>
    Task<IReadOnlyList<SlaPolicy>> PoliciesForAsync(IncidentPriority priority, CancellationToken cancellationToken);

    void Add(Incident incident);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public sealed record ReportIncidentCommand(string Title, string Description, int CategoryId, IncidentPriority Priority);

/// <summary>Anyone with an active account can report an incident (ADR-017 decision 5).</summary>
public sealed class ReportIncident(IIncidentStore store, ICurrentUser currentUser, TimeProvider clock)
{
    public async Task<Incident> HandleAsync(ReportIncidentCommand command, CancellationToken cancellationToken)
    {
        var me = await currentUser.GetUserIdAsync(cancellationToken);
        var category = await store.FindCategoryAsync(command.CategoryId, cancellationToken)
            ?? throw new DomainValidationException("incident.category_unknown", $"There is no incident category {command.CategoryId}.");
        var policy = SlaPolicy.Choose(await store.PoliciesForAsync(command.Priority, cancellationToken), command.Priority, category.Id,
            clock.GetUtcNow());

        var incident = Incident.Report(command.Title, command.Description, category, command.Priority, policy, me, clock);
        store.Add(incident);
        await store.SaveChangesAsync(cancellationToken);
        return incident;
    }
}
