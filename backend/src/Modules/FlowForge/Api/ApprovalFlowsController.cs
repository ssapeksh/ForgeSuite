using ForgeSuite.BuildingBlocks.Identity;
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
/// new version: requests already submitted keep the steps they were routed with.
/// </summary>
[ApiController]
[Route("api/approval-flows")]
public sealed class ApprovalFlowsController(FlowForgeDbContext dbContext) : ControllerBase
{
    /// <summary>The current version of every flow, active and deactivated.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<ApprovalFlowDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<ApprovalFlowDto>> List(CancellationToken cancellationToken) =>
        (await Flows().Where(x => x.IsCurrent).OrderBy(x => x.Key).ToListAsync(cancellationToken))
        .Select(ApprovalFlowDto.From).ToList();

    [HttpGet("{key}")]
    [ProducesResponseType(typeof(ApprovalFlowDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApprovalFlowDto>> GetByKey(string key, CancellationToken cancellationToken)
    {
        var normalized = key.Trim().ToLowerInvariant();
        var flow = await Flows().SingleOrDefaultAsync(x => x.Key == normalized && x.IsCurrent, cancellationToken);
        return flow is null ? NotFound() : ApprovalFlowDto.From(flow);
    }

    /// <summary>Every version of a flow, newest first.</summary>
    [HttpGet("{key}/versions")]
    [ProducesResponseType(typeof(IReadOnlyList<ApprovalFlowDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<ApprovalFlowDto>>> Versions(string key, CancellationToken cancellationToken)
    {
        var normalized = key.Trim().ToLowerInvariant();
        var versions = await Flows().Where(x => x.Key == normalized).OrderByDescending(x => x.Version).ToListAsync(cancellationToken);
        return versions.Count == 0 ? NotFound() : versions.Select(ApprovalFlowDto.From).ToList();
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
        return CreatedAtAction(nameof(GetByKey), new { key = flow.Key }, ApprovalFlowDto.From(flow));
    }

    /// <summary>Replace the name and steps. Creates the next version; returns it.</summary>
    [HttpPut("{key}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(ApprovalFlowDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ApprovalFlowDto> Update(
        string key, UpdateApprovalFlowDto dto, [FromServices] UpdateApprovalFlow useCase, CancellationToken cancellationToken) =>
        ApprovalFlowDto.From(await useCase.HandleAsync(new UpdateApprovalFlowCommand(key, dto.Name, ToDefinitions(dto.Steps)), cancellationToken));

    /// <summary>Stop using a flow. Not allowed for the default flow or while active rules point at it (409).</summary>
    [HttpPost("{key}/deactivate")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(ApprovalFlowDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ApprovalFlowDto> Deactivate(string key, [FromServices] DeactivateApprovalFlow useCase, CancellationToken cancellationToken) =>
        ApprovalFlowDto.From(await useCase.HandleAsync(key, cancellationToken));

    private IQueryable<ApprovalFlow> Flows() => dbContext.ApprovalFlows.AsNoTracking().Include(x => x.Steps);

    private static List<ApprovalStepDefinition> ToDefinitions(IReadOnlyList<ApprovalStepInputDto> steps) =>
        steps.Select((step, i) => step.ToDefinition(i + 1)).ToList();
}
