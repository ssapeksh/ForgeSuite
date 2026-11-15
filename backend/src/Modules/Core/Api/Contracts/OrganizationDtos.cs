using System.ComponentModel.DataAnnotations;
using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.Modules.Core.Domain;

namespace ForgeSuite.Modules.Core.Api.Contracts;

// Validation attributes sit on the record parameters, not [property: …] targets (see ISSUE-001).

public sealed record CreateDepartmentDto(
    [Required, RegularExpression("^[A-Za-z0-9-]{2,32}$", ErrorMessage = "Code must be 2-32 letters, digits or hyphens.")] string Code,
    [Required, StringLength(200, MinimumLength = 2)] string Name,
    int? ParentDepartmentId);

public sealed record UpdateDepartmentDto(
    [Required, StringLength(200, MinimumLength = 2)] string Name,
    int? ParentDepartmentId);

/// <summary>
/// One department with its version (P6-4b: send it back in If-Match to edit) and who created and last changed it; a
/// null name with <see cref="Guid.Empty"/> is the system (seeders, rows from before the audit columns).
/// </summary>
public sealed record DepartmentDto(
    int Id, string Code, string Name, int? ParentDepartmentId, bool IsActive, Guid CreatedBy, string? CreatedByName, Guid UpdatedBy,
    string? UpdatedByName, string ETag);

public sealed record DepartmentNodeDto(int Id, string Code, string Name, bool IsActive, IReadOnlyList<DepartmentNodeDto> Children);

public sealed record CreatePositionDto(
    [Range(1, int.MaxValue)] int DepartmentId,
    [Required, StringLength(200, MinimumLength = 2)] string Title,
    [Range(0, 1000)] int Rank,
    int? ReportsToPositionId);

public sealed record UpdatePositionDto(
    [Range(1, int.MaxValue)] int DepartmentId,
    [Required, StringLength(200, MinimumLength = 2)] string Title,
    [Range(0, 1000)] int Rank,
    int? ReportsToPositionId);

/// <summary>One position with its version (P6-4b: send it back in If-Match to edit) and who created and last changed it.</summary>
public sealed record PositionDto(
    int Id, int DepartmentId, string Title, int Rank, int? ReportsToPositionId, bool IsActive, Guid CreatedBy, string? CreatedByName,
    Guid UpdatedBy, string? UpdatedByName, string ETag);

public sealed record AssignPositionDto(Guid UserId, [Range(1, int.MaxValue)] int PositionId, bool MakePrimary = false);

public sealed record EndAssignmentDto(int? NewPrimaryAssignmentId);

/// <summary>
/// One user holding one position, with names (P6-4a decision 4a): who, which position in which department, and who
/// assigned it and changed it last. A null name with <see cref="Guid.Empty"/> is the system: a seeder, or a row from
/// before the audit columns existed.
/// </summary>
public sealed record AssignmentDto(
    int Id, Guid UserId, string UserDisplayName, int PositionId, string PositionTitle, int DepartmentId, string DepartmentName, bool IsPrimary,
    DateTimeOffset StartsOnUtc, DateTimeOffset? EndsOnUtc, Guid CreatedBy, string? CreatedByName, Guid UpdatedBy, string? UpdatedByName);

public sealed record PreProvisionUserDto(
    [Required, StringLength(200, MinimumLength = 1)] string ExternalSubjectId,
    [Required, StringLength(200, MinimumLength = 1)] string DisplayName,
    [EmailAddress, StringLength(320)] string? Email);

public sealed record UserDto(
    Guid Id, string ExternalSubjectId, string DisplayName, string? Email, UserStatus Status, string? StatusReason,
    Guid? StatusChangedBy, DateTimeOffset? StatusChangedAtUtc, DateTimeOffset CreatedAtUtc, DateTimeOffset? LastSeenAtUtc, string ETag)
{
    public static UserDto From(AppUser u) => new(
        u.Id, u.ExternalSubjectId, u.DisplayName, u.Email, u.Status, u.StatusReason,
        u.StatusChangedBy, u.StatusChangedAtUtc, u.CreatedAtUtc, u.LastSeenAtUtc, EntityTag.Format(u.StatusVersion));
}

/// <summary>Approve body (optional): a position to assign in the same step (ADR-012).</summary>
public sealed record ApproveUserDto([Range(1, int.MaxValue)] int? PositionId);

/// <summary>Reject / deactivate body. The reason is checked by the domain, so a missing one answers 400 user.reason_required.</summary>
public sealed record UserStatusReasonDto([StringLength(AppUser.ReasonMaxLength)] string? Reason);

public sealed record MyAssignmentDto(int AssignmentId, int PositionId, string PositionTitle, int DepartmentId, string DepartmentName, bool IsPrimary);

public sealed record MeDto(
    Guid Id, string DisplayName, string? Email, UserStatus Status, IReadOnlyList<string> Roles, IReadOnlyList<MyAssignmentDto> Assignments);
