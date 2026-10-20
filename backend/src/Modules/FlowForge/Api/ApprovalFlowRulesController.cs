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
using Microsoft.Extensions.Options;

namespace ForgeSuite.Modules.FlowForge.Api;

/// <summary>
/// Rules that choose a flow for a request (ADR-010). Active rules are tried in evaluation order and the
/// first match wins; when none matches, the default flow is used.
/// </summary>
[ApiController]
[Route("api/approval-flow-rules")]
public sealed class ApprovalFlowRulesController(FlowForgeDbContext dbContext, IOptions<FlowForgeOptions> options) : ControllerBase
{
    /// <summary>Rules in the order they are evaluated. Deactivated rules only with includeInactive=true.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<ApprovalFlowRuleDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<ApprovalFlowRuleDto>> List([FromQuery] bool includeInactive, CancellationToken cancellationToken)
    {
        var query = dbContext.ApprovalFlowRules.AsNoTracking();
        if (!includeInactive)
            query = query.Where(x => x.IsActive);

        return await Project(query.OrderByDescending(x => x.IsActive).ThenBy(x => x.EvaluationOrder).ThenBy(x => x.Id))
            .ToListAsync(cancellationToken);
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(ApprovalFlowRuleDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApprovalFlowRuleDto>> GetById(int id, CancellationToken cancellationToken)
    {
        var rule = await Project(dbContext.ApprovalFlowRules.AsNoTracking().Where(x => x.Id == id)).SingleOrDefaultAsync(cancellationToken);
        return rule is null ? NotFound() : WithETag(rule);
    }

    [HttpPost]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(ApprovalFlowRuleDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApprovalFlowRuleDto>> Create(
        ApprovalFlowRuleInputDto dto, [FromServices] CreateApprovalFlowRule useCase, CancellationToken cancellationToken)
    {
        var rule = await useCase.HandleAsync(ToInput(dto), cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = rule.Id }, await ReadAsync(rule.Id, cancellationToken));
    }

    /// <summary>Replace a rule. Needs If-Match (428 without, 412 when stale).</summary>
    [HttpPut("{id:int}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(ApprovalFlowRuleDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<ApprovalFlowRuleDto> Update(
        int id, ApprovalFlowRuleInputDto dto, [FromServices] UpdateApprovalFlowRule useCase, CancellationToken cancellationToken)
    {
        await useCase.HandleAsync(id, ToInput(dto), Request.RequiredIfMatch(), cancellationToken);
        return await ReadAsync(id, cancellationToken);
    }

    [HttpPost("{id:int}/deactivate")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(ApprovalFlowRuleDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    public async Task<ApprovalFlowRuleDto> Deactivate(int id, [FromServices] DeactivateApprovalFlowRule useCase, CancellationToken cancellationToken)
    {
        await useCase.HandleAsync(id, Request.OptionalIfMatch(), cancellationToken);
        return await ReadAsync(id, cancellationToken);
    }

    private static ApprovalFlowRuleInput ToInput(ApprovalFlowRuleInputDto dto) =>
        new(dto.Name, dto.EvaluationOrder, dto.FlowKey, dto.DepartmentId, dto.RequestTypeCode, dto.MinAmount, dto.MaxAmount, dto.Priority);

    private async Task<ApprovalFlowRuleDto> ReadAsync(int id, CancellationToken cancellationToken) =>
        WithETag(await Project(dbContext.ApprovalFlowRules.AsNoTracking().Where(x => x.Id == id)).SingleAsync(cancellationToken));

    private ApprovalFlowRuleDto WithETag(ApprovalFlowRuleDto dto)
    {
        Response.SetETag(dto.ETag);
        return dto;
    }

    private IQueryable<ApprovalFlowRuleDto> Project(IQueryable<ApprovalFlowRule> query)
    {
        var currency = options.Value.Currency;
        return query.Select(x => new ApprovalFlowRuleDto(
            x.Id, x.Name, x.EvaluationOrder, x.FlowKey, x.DepartmentId,
            dbContext.RequestTypes.Where(t => t.Id == x.RequestTypeId).Select(t => t.Code).SingleOrDefault(),
            x.MinAmount, x.MaxAmount, currency, x.Priority, x.IsActive,
            EntityTag.Format(EF.Property<byte[]>(x, RowVersionExtensions.PropertyName))));
    }
}
