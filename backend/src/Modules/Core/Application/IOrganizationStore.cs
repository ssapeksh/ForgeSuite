using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.Modules.Core.Domain;

namespace ForgeSuite.Modules.Core.Application;

/// <summary>Persistence port for the Core use cases. Implemented in Infrastructure with EF Core.</summary>
public interface IOrganizationStore
{
    Task<Department?> FindDepartmentAsync(int id, CancellationToken cancellationToken);
    Task<bool> DepartmentCodeExistsAsync(string code, CancellationToken cancellationToken);

    /// <summary>The ancestors of <paramref name="departmentId"/> (not itself), nearest first.</summary>
    Task<IReadOnlyList<int>> GetDepartmentAncestorIdsAsync(int departmentId, CancellationToken cancellationToken);

    Task<bool> HasActiveChildDepartmentsAsync(int departmentId, CancellationToken cancellationToken);
    Task<bool> HasActivePositionsAsync(int departmentId, CancellationToken cancellationToken);
    void Add(Department department);

    Task<Position?> FindPositionAsync(int id, CancellationToken cancellationToken);

    /// <summary>The positions above <paramref name="positionId"/> (not itself), nearest first.</summary>
    Task<IReadOnlyList<int>> GetReportingChainIdsAsync(int positionId, CancellationToken cancellationToken);

    Task<bool> HasActiveHoldersAsync(int positionId, CancellationToken cancellationToken);
    Task<bool> HasActiveReportsAsync(int positionId, CancellationToken cancellationToken);
    void Add(Position position);

    Task<UserAssignments> GetUserAssignmentsAsync(Guid userId, CancellationToken cancellationToken);
    Task<PositionAssignment?> FindAssignmentAsync(int id, CancellationToken cancellationToken);
    void Add(PositionAssignment assignment);

    Task<AppUser?> FindUserAsync(Guid id, CancellationToken cancellationToken);
    Task<bool> SubjectExistsAsync(string externalSubjectId, CancellationToken cancellationToken);
    void Add(AppUser user);

    /// <summary>
    /// Serialises changes to one tree (ISSUE-024): opens a transaction holding an exclusive lock on it, so a second
    /// re-parenting waits until this one commits and then reads the new chain. Take it BEFORE reading the chain;
    /// save, then <see cref="IStructureLock.CommitAsync"/>. Disposing without committing rolls back.
    /// Throws a 409 org.change_in_progress if the lock isn't free within OrganizationOptions.StructureLockTimeout.
    /// </summary>
    Task<IStructureLock> LockStructureAsync(OrgStructure structure, CancellationToken cancellationToken);

    /// <summary>
    /// 412 concurrency.stale when <paramref name="ifMatch"/> doesn't match the version the entity was read with
    /// (ADR-004; departments and positions since P6-4b). A null <paramref name="ifMatch"/> checks nothing.
    /// </summary>
    void EnsureVersion(object entity, IfMatch? ifMatch, string what);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>The two trees whose cycle checks read a chain of other rows.</summary>
public enum OrgStructure
{
    DepartmentTree,
    ReportingLines,
}

public interface IStructureLock : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}
