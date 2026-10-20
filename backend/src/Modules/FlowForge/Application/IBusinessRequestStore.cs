using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.Modules.FlowForge.Domain;

namespace ForgeSuite.Modules.FlowForge.Application;

/// <summary>Persistence port for the FlowForge use cases. Implemented in Infrastructure with EF Core.</summary>
public interface IBusinessRequestStore
{
    /// <summary>A request with its approval steps, tracked for changes; null if it doesn't exist.</summary>
    Task<BusinessRequest?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<RequestType?> FindActiveRequestTypeAsync(string code, CancellationToken cancellationToken);

    /// <summary>412 concurrency.stale when <paramref name="ifMatch"/> is given and the loaded request has a different version (ADR-004).</summary>
    void EnsureVersion(BusinessRequest request, IfMatch? ifMatch);

    void Add(BusinessRequest request);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}
