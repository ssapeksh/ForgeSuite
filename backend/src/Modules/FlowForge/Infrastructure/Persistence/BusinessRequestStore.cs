using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.FlowForge.Application;
using ForgeSuite.Modules.FlowForge.Domain;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.FlowForge.Infrastructure.Persistence;

internal sealed class BusinessRequestStore(FlowForgeDbContext db) : IBusinessRequestStore
{
    public Task<BusinessRequest?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.BusinessRequests.Include(x => x.ApprovalSteps).SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<RequestType?> FindActiveRequestTypeAsync(string code, CancellationToken cancellationToken) =>
        db.RequestTypes.SingleOrDefaultAsync(x => x.Code == code && x.IsActive, cancellationToken);

    public void EnsureVersion(BusinessRequest request, IfMatch? ifMatch) => db.EnsureMatches(request, ifMatch, "request");

    public void Add(BusinessRequest request) => db.BusinessRequests.Add(request);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
