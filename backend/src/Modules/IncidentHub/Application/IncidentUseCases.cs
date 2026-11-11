using ForgeSuite.BuildingBlocks.Concurrency;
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

    /// <summary>The incident if <paramref name="viewer"/> may see it (tracked, for a command); otherwise null.</summary>
    Task<Incident?> FindVisibleAsync(Guid id, IncidentViewer viewer, CancellationToken cancellationToken);

    /// <summary>The incident about this source that isn't Closed, tracked (ADR-008); null when there is none.</summary>
    Task<Incident?> FindOpenBySourceAsync(IncidentSource source, CancellationToken cancellationToken);

    Task<IncidentCategory?> FindCategoryByCodeAsync(string code, CancellationToken cancellationToken);

    /// <summary>
    /// Inserts a new incident; false (and nothing saved, nothing left tracked) when a unique index refused it, e.g. an
    /// open incident for the same source already exists (UX_Incidents_OpenSource).
    /// </summary>
    Task<bool> TryAddAsync(Incident incident, CancellationToken cancellationToken);

    /// <summary>412 concurrency.stale when <paramref name="ifMatch"/> isn't the incident's current version (ADR-004).</summary>
    void EnsureVersion(Incident incident, IfMatch ifMatch);

    void Add(Incident incident);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public static class IncidentStoreExtensions
{
    /// <summary>The incident, or the same 404 for "doesn't exist" and "you may not see it" (ADR-013 pattern).</summary>
    public static async Task<Incident> RequireVisibleAsync(this IIncidentStore store, Guid id, IncidentViewer viewer,
        CancellationToken cancellationToken) =>
        await store.FindVisibleAsync(id, viewer, cancellationToken)
        ?? throw new DomainNotFoundException("incident.not_found", $"Incident {id} doesn't exist.");

    /// <summary>The category, or 400 incident.category_unknown.</summary>
    public static async Task<IncidentCategory> RequireCategoryAsync(this IIncidentStore store, int categoryId, CancellationToken cancellationToken) =>
        await store.FindCategoryAsync(categoryId, cancellationToken)
        ?? throw new DomainValidationException("incident.category_unknown", $"There is no incident category {categoryId}.");
}

public sealed record ReportIncidentCommand(string Title, string Description, int CategoryId, IncidentPriority Priority);

/// <summary>Anyone with an active account can report an incident (ADR-017 decision 5).</summary>
public sealed class ReportIncident(IIncidentStore store, ICurrentUser currentUser, TimeProvider clock)
{
    public async Task<Incident> HandleAsync(ReportIncidentCommand command, CancellationToken cancellationToken)
    {
        var me = await currentUser.GetUserIdAsync(cancellationToken);
        var category = await store.RequireCategoryAsync(command.CategoryId, cancellationToken);
        var policy = SlaPolicy.Choose(await store.PoliciesForAsync(command.Priority, cancellationToken), command.Priority, category.Id,
            clock.GetUtcNow());

        var incident = Incident.Report(command.Title, command.Description, category, command.Priority, policy, me, clock);
        store.Add(incident);
        await store.SaveChangesAsync(cancellationToken);
        return incident;
    }
}

/// <summary>What every lifecycle command is: one transition of one incident the caller can see (P3-1b).</summary>
public abstract record IncidentCommand;

public sealed record AssignIncident(Guid AssigneeId) : IncidentCommand;

public sealed record StartIncident : IncidentCommand;

public sealed record ResolveIncident(string Note) : IncidentCommand;

public sealed record ReopenIncident(string Note) : IncidentCommand;

public sealed record CloseIncident : IncidentCommand;

public sealed record TriageIncident(IncidentPriority Priority, int CategoryId, string Note) : IncidentCommand;

/// <summary>
/// Runs one lifecycle command (ADR-017): load the incident through the visibility rule (404), check If-Match (428/412,
/// ADR-004), let the incident decide (409 wrong status, 403 wrong person), save. Two agents acting on the same version
/// at once: the row version lets only the first save through.
/// </summary>
public sealed class ChangeIncident(IIncidentStore store, CurrentIncidentViewer viewer, SupportTeam team, TimeProvider clock)
{
    public async Task<Incident> HandleAsync(Guid id, IncidentCommand command, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        var caller = await viewer.GetAsync(cancellationToken);
        var incident = await store.RequireVisibleAsync(id, caller, cancellationToken);
        store.EnsureVersion(incident, ifMatch);
        var actor = caller.ToActor();

        switch (command)
        {
            case AssignIncident assign:
                await RequireTeamMemberAsync(assign.AssigneeId, cancellationToken);
                incident.Assign(assign.AssigneeId, actor, clock);
                break;
            case StartIncident:
                incident.Start(actor, clock);
                break;
            case ResolveIncident resolve:
                incident.Resolve(resolve.Note, actor, clock);
                break;
            case ReopenIncident reopen:
                incident.Reopen(reopen.Note, actor, clock);
                break;
            case CloseIncident:
                incident.Close(actor, clock);
                break;
            case TriageIncident triage:
                var category = await store.RequireCategoryAsync(triage.CategoryId, cancellationToken);
                // Deadlines restart from the REPORT time, so the policy that applies is chosen as of then (ADR-017).
                var policy = SlaPolicy.Choose(await store.PoliciesForAsync(triage.Priority, cancellationToken), triage.Priority, category.Id,
                    incident.CreatedAtUtc);
                incident.Triage(triage.Priority, category, policy, triage.Note, actor, clock);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(command), command.GetType().Name);
        }

        await store.SaveChangesAsync(cancellationToken);
        return incident;
    }

    private async Task RequireTeamMemberAsync(Guid assigneeId, CancellationToken cancellationToken)
    {
        if ((await team.MembersAsync(cancellationToken)).All(m => m.UserId != assigneeId))
            throw new DomainValidationException("incident.assignee_not_in_team",
                "Incidents can only be assigned to members of the support team (GET /api/incidents/assignees).");
    }
}

/// <summary>
/// A comment by anyone who can see the incident (decision 6a). No If-Match: comments are only ever added, so two
/// people commenting at once can't overwrite each other.
/// </summary>
public sealed class CommentOnIncident(IIncidentStore store, CurrentIncidentViewer viewer, TimeProvider clock)
{
    public async Task<IncidentComment> HandleAsync(Guid id, string body, CancellationToken cancellationToken)
    {
        var caller = await viewer.GetAsync(cancellationToken);
        var incident = await store.RequireVisibleAsync(id, caller, cancellationToken);
        var comment = incident.Comment(body, caller.ToActor(), clock);
        await store.SaveChangesAsync(cancellationToken);
        return comment;
    }
}
