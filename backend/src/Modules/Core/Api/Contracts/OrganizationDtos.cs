using System.ComponentModel.DataAnnotations;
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

public sealed record DepartmentDto(int Id, string Code, string Name, int? ParentDepartmentId, bool IsActive)
{
    public static DepartmentDto From(Department d) => new(d.Id, d.Code, d.Name, d.ParentDepartmentId, d.IsActive);
}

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

public sealed record PositionDto(int Id, int DepartmentId, string Title, int Rank, int? ReportsToPositionId, bool IsActive)
{
    public static PositionDto From(Position p) => new(p.Id, p.DepartmentId, p.Title, p.Rank, p.ReportsToPositionId, p.IsActive);
}

public sealed record AssignPositionDto(Guid UserId, [Range(1, int.MaxValue)] int PositionId, bool MakePrimary = false);

public sealed record EndAssignmentDto(int? NewPrimaryAssignmentId);

public sealed record AssignmentDto(int Id, Guid UserId, int PositionId, bool IsPrimary, DateTimeOffset StartsOnUtc, DateTimeOffset? EndsOnUtc)
{
    public static AssignmentDto From(PositionAssignment a) => new(a.Id, a.UserId, a.PositionId, a.IsPrimary, a.StartsOnUtc, a.EndsOnUtc);
}

public sealed record PreProvisionUserDto(
    [Required, StringLength(200, MinimumLength = 1)] string ExternalSubjectId,
    [Required, StringLength(200, MinimumLength = 1)] string DisplayName,
    [EmailAddress, StringLength(320)] string? Email);

public sealed record UserDto(Guid Id, string ExternalSubjectId, string DisplayName, string? Email, bool IsActive, DateTimeOffset? LastSeenAtUtc)
{
    public static UserDto From(AppUser u) => new(u.Id, u.ExternalSubjectId, u.DisplayName, u.Email, u.IsActive, u.LastSeenAtUtc);
}

public sealed record MyAssignmentDto(int AssignmentId, int PositionId, string PositionTitle, int DepartmentId, string DepartmentName, bool IsPrimary);

public sealed record MeDto(Guid Id, string DisplayName, string? Email, IReadOnlyList<string> Roles, IReadOnlyList<MyAssignmentDto> Assignments);
