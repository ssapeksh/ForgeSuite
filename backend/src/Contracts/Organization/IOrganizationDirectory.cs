namespace ForgeSuite.Contracts.Organization;

/// <summary>
/// Read-only view of the organisation (ADR-009), implemented by the Core module.
/// Other modules use this instead of reading the core schema.
/// </summary>
public interface IOrganizationDirectory
{
    /// <summary>The user's current (not ended) assignments; exactly one is primary when any exist.</summary>
    Task<IReadOnlyList<AssignmentInfo>> GetActiveAssignmentsAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>One assignment, ended or not; null if it doesn't exist.</summary>
    Task<AssignmentInfo?> GetAssignmentAsync(int assignmentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The positions above <paramref name="positionId"/>, nearest first, following ReportsTo.
    /// Includes vacant positions (no Active holders), so callers can decide to skip them.
    /// </summary>
    Task<IReadOnlyList<PositionInChain>> GetReportingChainAsync(int positionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Users who currently hold the position and whose account is Active (ADR-012). A position held only by
    /// pending or deactivated users has no holders here, so it reads as vacant.
    /// </summary>
    Task<IReadOnlyList<Guid>> GetActiveHoldersAsync(int positionId, CancellationToken cancellationToken = default);

    /// <summary>The department followed by its ancestors, nearest first.</summary>
    Task<IReadOnlyList<int>> GetDepartmentAncestryAsync(int departmentId, CancellationToken cancellationToken = default);

    /// <summary>One position, active or not; null if it doesn't exist.</summary>
    Task<PositionInfo?> GetPositionAsync(int positionId, CancellationToken cancellationToken = default);

    /// <summary>One department, active or not; null if it doesn't exist.</summary>
    Task<DepartmentInfo?> GetDepartmentAsync(int departmentId, CancellationToken cancellationToken = default);

    /// <summary>One department by its code (as stored: trimmed, upper case), active or not; null if there is none.</summary>
    Task<DepartmentInfo?> GetDepartmentByCodeAsync(string code, CancellationToken cancellationToken = default);

    /// <summary>
    /// Everyone with an Active account who currently holds an active position in the department or any department below
    /// it, one entry per position held, ordered by name (e.g. IncidentHub's support team, ADR-017).
    /// </summary>
    Task<IReadOnlyList<MemberInfo>> GetActiveMembersAsync(int departmentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Display names for the given user ids, whatever their account status (history shows people who have since left).
    /// Ids that don't exist are simply missing from the result.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default);
}

public sealed record AssignmentInfo(int AssignmentId, Guid UserId, int PositionId, int DepartmentId, bool IsPrimary, bool IsActive);

public sealed record PositionInChain(int PositionId, string Title, int Rank, int DepartmentId, IReadOnlyList<Guid> HolderUserIds)
{
    public bool IsVacant => HolderUserIds.Count == 0;
}

public sealed record PositionInfo(int PositionId, string Title, int Rank, int DepartmentId, bool IsActive);

public sealed record DepartmentInfo(int DepartmentId, string Code, string Name, int? ParentDepartmentId, bool IsActive);

public sealed record MemberInfo(Guid UserId, string DisplayName, int PositionId, string PositionTitle, int DepartmentId);
