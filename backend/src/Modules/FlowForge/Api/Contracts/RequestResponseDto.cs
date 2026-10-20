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
    IReadOnlyList<ApprovalStepDto> ApprovalSteps);

public sealed record ApprovalStepDto(
    int StepNumber,
    string Name,
    int ApproverPositionId,
    ApprovalStepStatus Status,
    Guid? DecidedBy,
    DateTimeOffset? DecidedAtUtc,
    string? Note);
