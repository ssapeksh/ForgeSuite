using ForgeSuite.Modules.FlowForge.Domain;

namespace ForgeSuite.Modules.FlowForge.Api.Contracts;

public sealed record RequestResponseDto(
    Guid Id,
    string Title,
    string Description,
    RequestStatus Status,
    string RequestTypeCode,
    decimal? Amount,
    string Currency,
    RequestPriority Priority,
    Guid CreatedBy,
    int? RaisedFromAssignmentId,
    int? DepartmentId,
    string? ApprovalFlowKey,
    int? ApprovalFlowVersion,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? SubmittedAtUtc,
    IReadOnlyList<ApprovalStepDto> ApprovalSteps,
    // Same value as the ETag header; send it back in If-Match (ADR-004). Lists carry it per row.
    string ETag)
{
    /// <summary>The creator's display name (P6-1), read through Core's directory after the query; null if unknown.</summary>
    public string? CreatedByName { get; init; }
}

public sealed record ApprovalStepDto(
    int StepNumber,
    string Name,
    int ApproverPositionId,
    ApprovalStepStatus Status,
    Guid? DecidedBy,
    DateTimeOffset? DecidedAtUtc,
    string? Note,
    string? Comment)
{
    /// <summary>The approver position's title and the decider's name (P6-1), from Core's directory; null if unknown.</summary>
    public string? ApproverPositionTitle { get; init; }

    public string? DecidedByName { get; init; }
}

/// <summary>
/// One line of a stock request (GET /api/requests/{id}/lines), with what StockPilot's catalog says about it now. The
/// catalog fields are null if the product or warehouse can't be found.
/// </summary>
public sealed record RequestLineDto(
    int LineNumber,
    Guid ProductId,
    string? Sku,
    string? ProductName,
    string? UnitCode,
    bool? ProductIsActive,
    Guid WarehouseId,
    string? WarehouseCode,
    string? WarehouseName,
    bool? WarehouseIsActive,
    decimal Quantity,
    Guid? ReservationId);

/// <summary>A kind of request (GET /api/request-types); <c>requiresStock</c>: it lists the stock it needs (ADR-008).</summary>
public sealed record RequestTypeDto(string Code, string Name, bool RequiresStock);

/// <summary>One line of a request's timeline (GET /api/requests/{id}/history).</summary>
public sealed record RequestHistoryEntryDto(
    RequestAction Action,
    RequestStatus? FromStatus,
    RequestStatus ToStatus,
    int? StepNumber,
    Guid ActorId,
    string? Comment,
    string? Details,
    DateTimeOffset OccurredAtUtc)
{
    /// <summary>Who did it, by name (P6-1), from Core's directory; null if unknown.</summary>
    public string? ActorName { get; init; }
}
