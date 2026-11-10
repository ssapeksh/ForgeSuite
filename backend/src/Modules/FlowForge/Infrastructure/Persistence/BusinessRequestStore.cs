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

    public async Task<T> InDecisionAsync<T>(Guid requestId, Func<Task<T>> work, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // UPDLOCK: readers still read, but a second decision waits here until this transaction ends. The lock order is
        // always this row first, then StockPilot's rows (on its own connection), and StockPilot never waits on FlowForge.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM [flowforge].[BusinessRequests] WITH (UPDLOCK, ROWLOCK) WHERE Id = {requestId};", cancellationToken);
        var result = await work();
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
