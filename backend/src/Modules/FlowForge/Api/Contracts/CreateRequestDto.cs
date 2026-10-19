using System.ComponentModel.DataAnnotations;
using ForgeSuite.Modules.FlowForge.Domain;

namespace ForgeSuite.Modules.FlowForge.Api.Contracts;

// Validation attributes target the constructor parameters: MVC validates record parameters and
// throws if they are placed on the generated properties instead (ISSUE-001).
public sealed record CreateRequestDto(
    [Required, StringLength(160, MinimumLength = 3)] string Title,
    [Required, StringLength(4000, MinimumLength = 3)] string Description,
    [StringLength(32)] string? RequestTypeCode = null,
    [Range(typeof(decimal), "0", "9999999999999999.99")] decimal? Amount = null,
    RequestPriority? Priority = null,
    int? AssignmentId = null
);

public sealed record UpdateRequestDto(
    [Required, StringLength(160, MinimumLength = 3)] string Title,
    [Required, StringLength(4000, MinimumLength = 3)] string Description,
    [StringLength(32)] string? RequestTypeCode = null,
    [Range(typeof(decimal), "0", "9999999999999999.99")] decimal? Amount = null,
    RequestPriority? Priority = null
);
