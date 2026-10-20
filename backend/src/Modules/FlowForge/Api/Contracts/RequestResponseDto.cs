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
    string ETag);

public sealed record ApprovalStepDto(
    int StepNumber,
    string Name,
    int ApproverPositionId,
    ApprovalStepStatus Status,
    Guid? DecidedBy,
    DateTimeOffset? DecidedAtUtc,
    string? Note,
    string? Comment);

/// <summary>One line of a request's timeline (GET /api/requests/{id}/history).</summary>
public sealed record RequestHistoryEntryDto(
    RequestAction Action,
    RequestStatus? FromStatus,
    RequestStatus ToStatus,
    int? StepNumber,
    Guid ActorId,
    string? Comment,
    string? Details,
    DateTimeOffset OccurredAtUtc);
