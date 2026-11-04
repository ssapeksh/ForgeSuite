using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.IncidentHub.Application;
using ForgeSuite.Modules.IncidentHub.Domain;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.IncidentHub.Infrastructure.Persistence;

internal sealed class IncidentStore(IncidentHubDbContext db) : IIncidentStore
{
    public Task<IncidentCategory?> FindCategoryAsync(int categoryId, CancellationToken cancellationToken) =>
        db.IncidentCategories.AsNoTracking().SingleOrDefaultAsync(x => x.Id == categoryId, cancellationToken);

    public async Task<IReadOnlyList<SlaPolicy>> PoliciesForAsync(IncidentPriority priority, CancellationToken cancellationToken) =>
        await db.SlaPolicies.AsNoTracking().Where(x => x.Priority == priority).ToListAsync(cancellationToken);

    // Only the incident row: commands append history and comments, they never need the old ones.
    public Task<Incident?> FindVisibleAsync(Guid id, IncidentViewer viewer, CancellationToken cancellationToken) =>
        db.Incidents.VisibleTo(viewer).SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public void EnsureVersion(Incident incident, IfMatch ifMatch) => db.EnsureMatches(incident, ifMatch, "incident");

    public void Add(Incident incident) => db.Incidents.Add(incident);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
