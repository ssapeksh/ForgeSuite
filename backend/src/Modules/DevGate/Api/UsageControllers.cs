using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.DevGate.Api.Contracts;
using ForgeSuite.Modules.DevGate.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace ForgeSuite.Modules.DevGate.Api;

/// <summary>An admin's usage report for one client (P4-3 decision 5a): by day, the busiest routes, and the month against the quota.</summary>
[ApiController]
[Route("api/clients/{id:guid}/usage")]
[Authorize(Roles = Roles.Admin)]
public sealed class ClientUsageController(UsageQueries usage, TimeProvider clock) : ControllerBase
{
    /// <summary>From <paramref name="fromUtc"/> (inclusive) to <paramref name="toUtc"/> (exclusive): default the last 30 days, at most 90.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(ClientUsageDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClientUsageDto>> Get(Guid id, [FromQuery] DateTimeOffset? fromUtc, [FromQuery] DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var (from, to) = UsageQueries.Range(fromUtc, toUtc, now);
        if (await usage.MonthToDateAsync(id, now, cancellationToken) is not { } month)
            return NotFound();

        return new ClientUsageDto(id, month.Plan, from, to, await usage.DaysAsync(id, from, to, cancellationToken),
            await usage.TopRoutesAsync(id, from, to, cancellationToken), month.Month);
    }
}

/// <summary>
/// Admins: this month's usage across every client (P6-3, closes ISSUE-080), for the Dashboard. Month to date only
/// (decision 4a): the quota it's measured against is monthly; one client's longer history is its own report.
/// </summary>
[ApiController]
[Route("api/usage")]
[Authorize(Roles = Roles.Admin)]
public sealed class UsageSummaryController(UsageQueries usage, TimeProvider clock) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(UsageSummaryDto), StatusCodes.Status200OK)]
    public Task<UsageSummaryDto> Get(CancellationToken cancellationToken) => usage.MonthSummaryAsync(clock.GetUtcNow(), cancellationToken);
}

/// <summary>
/// A client's own usage (needs usage.read): this month against its plan's quota and the last 30 days. The call itself
/// is recorded after it has answered, so it isn't in its own numbers yet.
/// </summary>
[ApiController]
[ExternalApi]
[Route(ExternalApi.RoutePrefix)]
[RequireScope(ExternalScopes.UsageRead)]
public sealed class ExternalUsageController(UsageQueries usage, TimeProvider clock) : ControllerBase
{
    [HttpGet("usage")]
    [ProducesResponseType(typeof(ExternalUsageDto), StatusCodes.Status200OK)]
    public async Task<ExternalUsageDto> Get(CancellationToken cancellationToken)
    {
        var caller = HttpContext.Features.Get<ExternalCaller>()
                     ?? throw new InvalidOperationException("An external endpoint ran without an authenticated API key.");
        var now = clock.GetUtcNow();
        var (from, to) = UsageQueries.Range(null, now, now);
        var month = await usage.MonthToDateAsync(caller.ClientId, now, cancellationToken)
                    ?? throw new InvalidOperationException("An accepted key's client has no active plan.");
        return new ExternalUsageDto(month.Plan, month.Month, await usage.DaysAsync(caller.ClientId, from, to, cancellationToken));
    }
}
