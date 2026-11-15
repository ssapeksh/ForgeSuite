using System.ComponentModel.DataAnnotations;
using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.FlowForge.Domain;

namespace ForgeSuite.Modules.FlowForge.Api.Contracts;

// Validation attributes target the constructor parameters (ISSUE-001).

/// <summary>One step as sent by an admin: a kind plus exactly that kind's parameter.</summary>
public sealed record ApprovalStepInputDto(
    [Required, StringLength(200, MinimumLength = 1)] string Name,
    [Required] ApproverKind? Kind,
    int? LevelsUp = null,
    int? MinRank = null,
    int? PositionId = null)
{
    internal ApprovalStepDefinition ToDefinition(int stepNumber) => new(Name, Kind switch
    {
        ApproverKind.ReportingLine when LevelsUp is { } levels && MinRank is null && PositionId is null => new ReportingLineRule(levels),
        ApproverKind.UpToRank when MinRank is { } rank && LevelsUp is null && PositionId is null => new UpToRankRule(rank),
        ApproverKind.FixedPosition when PositionId is { } id && LevelsUp is null && MinRank is null => new FixedPositionRule(id),
        _ => throw new DomainValidationException("flow.step_parameters",
            $"Step {stepNumber} ('{Name}'): a {Kind} step takes exactly one parameter: {ParameterFor(Kind)}.")
    });

    private static string ParameterFor(ApproverKind? kind) => kind switch
    {
        ApproverKind.ReportingLine => "levelsUp",
        ApproverKind.UpToRank => "minRank",
        ApproverKind.FixedPosition => "positionId",
        _ => "see the kind"
    };
}

public sealed record CreateApprovalFlowDto(
    [Required, StringLength(ApprovalFlow.MaxKeyLength, MinimumLength = 2)] string Key,
    [Required, StringLength(ApprovalFlow.MaxNameLength, MinimumLength = 3)] string Name,
    [Required, MinLength(1), MaxLength(ApprovalFlow.MaxSteps)] IReadOnlyList<ApprovalStepInputDto> Steps);

public sealed record UpdateApprovalFlowDto(
    [Required, StringLength(ApprovalFlow.MaxNameLength, MinimumLength = 3)] string Name,
    [Required, MinLength(1), MaxLength(ApprovalFlow.MaxSteps)] IReadOnlyList<ApprovalStepInputDto> Steps);

/// <param name="ETag">Same value as the ETag header; PUT, deactivate and reactivate take it in If-Match (ADR-004).</param>
/// <param name="CreatedByName">Who saved this version (P6-5a); null with <see cref="Guid.Empty"/> is the system (the seeded default flow, rows from before the audit columns).</param>
/// <param name="UpdatedByName">Who changed this version's row last: deactivated, reactivated or replaced it.</param>
public sealed record ApprovalFlowDto(
    string Key, string Name, int Version, bool IsCurrent, bool IsActive, bool IsDefault, DateTimeOffset CreatedAtUtc,
    IReadOnlyList<ApprovalFlowStepDto> Steps, string ETag, Guid CreatedBy, string? CreatedByName, Guid UpdatedBy, string? UpdatedByName);

public sealed record ApprovalFlowStepDto(int StepNumber, string Name, ApproverKind Kind, int? LevelsUp, int? MinRank, int? PositionId);

/// <summary>Create or replace a rule. Leave a condition out (null) to match any value.</summary>
public sealed record ApprovalFlowRuleInputDto(
    [Required, StringLength(ApprovalFlowRule.MaxNameLength, MinimumLength = 3)] string Name,
    [Range(1, int.MaxValue)] int EvaluationOrder,
    [Required, StringLength(ApprovalFlow.MaxKeyLength, MinimumLength = 2)] string FlowKey,
    int? DepartmentId = null,
    [StringLength(32)] string? RequestTypeCode = null,
    [Range(typeof(decimal), "0", "9999999999999999.99")] decimal? MinAmount = null,
    [Range(typeof(decimal), "0", "9999999999999999.99")] decimal? MaxAmount = null,
    RequestPriority? Priority = null);

/// <param name="CreatedByName">Who created the rule (P6-5a); null with <see cref="Guid.Empty"/> is the system.</param>
public sealed record ApprovalFlowRuleDto(
    int Id, string Name, int EvaluationOrder, string FlowKey, int? DepartmentId, string? RequestTypeCode,
    decimal? MinAmount, decimal? MaxAmount, string Currency, RequestPriority? Priority, bool IsActive, string ETag,
    Guid CreatedBy, string? CreatedByName, Guid UpdatedBy, string? UpdatedByName);
