using ForgeSuite.Modules.FlowForge.Domain;

namespace ForgeSuite.Modules.FlowForge.Application;

/// <summary>Persistence port for the FlowForge use cases. Implemented in Infrastructure with EF Core.</summary>
public interface IBusinessRequestStore
{
    /// <summary>A request with its approval steps, tracked for changes; null if it doesn't exist.</summary>
    Task<BusinessRequest?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<RequestType?> FindActiveRequestTypeAsync(string code, CancellationToken cancellationToken);

    void Add(BusinessRequest request);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}
