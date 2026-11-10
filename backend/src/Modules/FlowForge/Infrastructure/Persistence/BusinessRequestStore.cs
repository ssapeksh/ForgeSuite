using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.FlowForge.Application;
using ForgeSuite.Modules.FlowForge.Domain;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.FlowForge.Infrastructure.Persistence;

internal sealed class BusinessRequestStore(FlowForgeDbContext db) : IBusinessRequestStore
{
    public Task<BusinessRequest?> FindVisibleAsync(Guid id, RequestViewer viewer, CancellationToken cancellationToken) =>
        db.BusinessRequests.VisibleTo(viewer)
            .Include(x => x.ApprovalSteps)
            .Include(x => x.Lines)
            .AsSplitQuery() // two collections: one query each, not their cross product
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<RequestType?> FindActiveRequestTypeAsync(string code, CancellationToken cancellationToken) =>
        db.RequestTypes.SingleOrDefaultAsync(x => x.Code == code && x.IsActive, cancellationToken);

    public Task<RequestType> GetRequestTypeAsync(int id, CancellationToken cancellationToken) =>
        db.RequestTypes.AsNoTracking().SingleAsync(x => x.Id == id, cancellationToken);

    public void EnsureVersion(BusinessRequest request, IfMatch? ifMatch) => db.EnsureMatches(request, ifMatch, "request");

    public void Add(BusinessRequest request) => db.BusinessRequests.Add(request);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
