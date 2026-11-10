using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.Modules.FlowForge.Domain;

namespace ForgeSuite.Modules.FlowForge.Application;

/// <summary>Persistence port for the FlowForge use cases. Implemented in Infrastructure with EF Core.</summary>
public interface IBusinessRequestStore
{
    /// <summary>
    /// A request with its approval steps, tracked for changes; null if it doesn't exist <b>or the viewer may not see it</b>
    /// (ADR-013). There is deliberately no lookup without a viewer, so no command can act on a request its caller can't see.
    /// </summary>
    Task<BusinessRequest?> FindVisibleAsync(Guid id, RequestViewer viewer, CancellationToken cancellationToken);

    Task<RequestType?> FindActiveRequestTypeAsync(string code, CancellationToken cancellationToken);

    /// <summary>The request's own type, active or not (a draft keeps the type it was saved with).</summary>
    Task<RequestType> GetRequestTypeAsync(int id, CancellationToken cancellationToken);

    /// <summary>412 concurrency.stale when <paramref name="ifMatch"/> is given and the loaded request has a different version (ADR-004).</summary>
    void EnsureVersion(BusinessRequest request, IfMatch? ifMatch);

    void Add(BusinessRequest request);

    /// <summary>
    /// Runs <paramref name="work"/> (load, decide, save) in a transaction that first takes an update lock on the request's
    /// row (ADR-008 amendment), so two decisions on one request run one after the other. The second then sees the first's
    /// result (409 request.not_pending) before it touches anything in another module, such as releasing stock.
    /// </summary>
    Task<T> InDecisionAsync<T>(Guid requestId, Func<Task<T>> work, CancellationToken cancellationToken);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}
