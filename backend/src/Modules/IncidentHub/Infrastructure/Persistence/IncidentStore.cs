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

    public void Add(Incident incident) => db.Incidents.Add(incident);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
