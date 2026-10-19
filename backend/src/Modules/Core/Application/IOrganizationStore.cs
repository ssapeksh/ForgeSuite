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

    Task SaveChangesAsync(CancellationToken cancellationToken);
}
