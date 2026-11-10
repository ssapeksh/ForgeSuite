using System.ComponentModel.DataAnnotations;
using ForgeSuite.Modules.FlowForge.Domain;

namespace ForgeSuite.Modules.FlowForge.Api.Contracts;

// Validation attributes target the constructor parameters: MVC validates record parameters and
// throws if they are placed on the generated properties instead (ISSUE-001).
public sealed record CreateRequestDto(
    [Required, StringLength(BusinessRequest.TitleMaxLength, MinimumLength = 3)] string Title,
    [Required, StringLength(BusinessRequest.DescriptionMaxLength, MinimumLength = 3)] string Description,
    [StringLength(32)] string? RequestTypeCode = null,
    [Range(typeof(decimal), "0", "9999999999999999.99")] decimal? Amount = null,
    RequestPriority? Priority = null,
    int? AssignmentId = null,
    IReadOnlyList<RequestLineInputDto>? Lines = null
);

/// <summary>Replaces the draft as a whole, lines included: leave <c>lines</c> out and the draft has none.</summary>
public sealed record UpdateRequestDto(
    [Required, StringLength(BusinessRequest.TitleMaxLength, MinimumLength = 3)] string Title,
    [Required, StringLength(BusinessRequest.DescriptionMaxLength, MinimumLength = 3)] string Description,
    [StringLength(32)] string? RequestTypeCode = null,
    [Range(typeof(decimal), "0", "9999999999999999.99")] decimal? Amount = null,
    RequestPriority? Priority = null,
    IReadOnlyList<RequestLineInputDto>? Lines = null
);

/// <summary>
/// One item a stock request needs (ADR-008): StockPilot product and warehouse ids, and the quantity in the product's
/// unit. Only for request types that need stock (STOCK); at most 20, one per product and warehouse.
/// </summary>
public sealed record RequestLineInputDto(
    [Required] Guid? ProductId,
    [Required] Guid? WarehouseId,
    [Required, Range(typeof(decimal), "0.001", "999999999999999.999")] decimal? Quantity
);

/// <summary>Body of approve (optional) and reject (comment required there). An empty body is allowed.</summary>
public sealed record DecisionDto([StringLength(RequestHistoryEntry.MaxTextLength)] string? Comment = null);
