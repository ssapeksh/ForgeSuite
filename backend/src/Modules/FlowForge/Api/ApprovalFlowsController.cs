using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Http;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.FlowForge.Api.Contracts;
using ForgeSuite.Modules.FlowForge.Application;
using ForgeSuite.Modules.FlowForge.Domain;
using ForgeSuite.Modules.FlowForge.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.FlowForge.Api;

/// <summary>
/// Approval flows (ADR-010). Anyone signed in can read them; only admins change them. Every change adds a
/// new version: requests already submitted keep the steps they were routed with. Changes are guarded by the
/// current version's ETag (ADR-004).
/// </summary>
[ApiController]
[Route("api/approval-flows")]
public sealed class ApprovalFlowsController(FlowForgeDbContext dbContext) : ControllerBase
{
    /// <summary>The current version of every flow, active and deactivated.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<ApprovalFlowDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<ApprovalFlowDto>> List(CancellationToken cancellationToken) =>
        await Project(dbContext.ApprovalFlows.Where(x => x.IsCurrent).OrderBy(x => x.Key)).ToListAsync(cancellationToken);

    [HttpGet("{key}")]
    [ProducesResponseType(typeof(ApprovalFlowDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApprovalFlowDto>> GetByKey(string key, CancellationToken cancellationToken)
    {
        var normalized = key.Trim().ToLowerInvariant();
        var flow = await Project(dbContext.ApprovalFlows.Where(x => x.Key == normalized && x.IsCurrent)).SingleOrDefaultAsync(cancellationToken);
        return flow is null ? NotFound() : WithETag(flow);
    }

    /// <summary>Every version of a flow, newest first.</summary>
    [HttpGet("{key}/versions")]
    [ProducesResponseType(typeof(IReadOnlyList<ApprovalFlowDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<ApprovalFlowDto>>> Versions(string key, CancellationToken cancellationToken)
    {
        var normalized = key.Trim().ToLowerInvariant();
        var versions = await Project(dbContext.ApprovalFlows.Where(x => x.Key == normalized).OrderByDescending(x => x.Version))
            .ToListAsync(cancellationToken);
        return versions.Count == 0 ? NotFound() : versions;
    }

    [HttpPost]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(ApprovalFlowDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApprovalFlowDto>> Create(
        CreateApprovalFlowDto dto, [FromServices] CreateApprovalFlow useCase, CancellationToken cancellationToken)
    {
        var flow = await useCase.HandleAsync(new CreateApprovalFlowCommand(dto.Key, dto.Name, ToDefinitions(dto.Steps)), cancellationToken);
        return CreatedAtAction(nameof(GetByKey), new { key = flow.Key }, await ReadAsync(flow.Id, cancellationToken));
    }

    /// <summary>
    /// Replace the name and steps. Creates the next version and returns it. Needs If-Match with the current
    /// version's ETag (428 without, 412 when someone else changed the flow first).
    /// </summary>
    [HttpPut("{key}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(ApprovalFlowDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<ApprovalFlowDto> Update(
        string key, UpdateApprovalFlowDto dto, [FromServices] UpdateApprovalFlow useCase, CancellationToken cancellationToken)
    {
        var next = await useCase.HandleAsync(
            new UpdateApprovalFlowCommand(key, dto.Name, ToDefinitions(dto.Steps), Request.RequiredIfMatch()), cancellationToken);
        return await ReadAsync(next.Id, cancellationToken);
    }

    /// <summary>Stop using a flow. Not allowed for the default flow or while active rules point at it (409). If-Match optional.</summary>
    [HttpPost("{key}/deactivate")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(ApprovalFlowDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    public async Task<ApprovalFlowDto> Deactivate(string key, [FromServices] DeactivateApprovalFlow useCase, CancellationToken cancellationToken)
    {
        var flow = await useCase.HandleAsync(key, Request.OptionalIfMatch(), cancellationToken);
        return await ReadAsync(flow.Id, cancellationToken);
    }

    /// <summary>A version as it is now, with its ETag also in the response header.</summary>
    private async Task<ApprovalFlowDto> ReadAsync(int id, CancellationToken cancellationToken) =>
        WithETag(await Project(dbContext.ApprovalFlows.Where(x => x.Id == id)).SingleAsync(cancellationToken));

    private ApprovalFlowDto WithETag(ApprovalFlowDto dto)
    {
        Response.SetETag(dto.ETag);
        return dto;
    }

    // Projected in SQL (CQRS-lite) so the rowversion comes along; the ETag is formatted client-side.
    private static IQueryable<ApprovalFlowDto> Project(IQueryable<ApprovalFlow> query) =>
        query.AsNoTracking().Select(x => new ApprovalFlowDto(
            x.Key, x.Name, x.Version, x.IsCurrent, x.IsActive, x.Key == ApprovalFlow.DefaultKey, x.CreatedAtUtc,
            x.Steps.OrderBy(s => s.StepNumber)
                .Select(s => new ApprovalFlowStepDto(s.StepNumber, s.Name, s.Kind, s.LevelsUp, s.MinRank, s.PositionId))
                .ToList(),
            EntityTag.Format(EF.Property<byte[]>(x, RowVersionExtensions.PropertyName))));

    private static List<ApprovalStepDefinition> ToDefinitions(IReadOnlyList<ApprovalStepInputDto> steps) =>
        steps.Select((step, i) => step.ToDefinition(i + 1)).ToList();
}
