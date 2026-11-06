using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.DevGate.Api.Contracts;
using ForgeSuite.Modules.DevGate.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.DevGate.Api;

/// <summary>The scope catalogue and the plans (with their rate limits). Seeded by the migration; read by admins.</summary>
[ApiController]
[Authorize(Roles = Roles.Admin)]
public sealed class DevGateReferenceController(DevGateDbContext db) : ControllerBase
{
    [HttpGet("api/scopes")]
    [ProducesResponseType(typeof(IReadOnlyList<ApiScopeDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<ApiScopeDto>> Scopes(CancellationToken cancellationToken) =>
        await db.ApiScopes.AsNoTracking().OrderBy(x => x.Name)
            .Select(x => new ApiScopeDto(x.Id, x.Name, x.Description, x.IsActive))
            .ToListAsync(cancellationToken);

    [HttpGet("api/plans")]
    [ProducesResponseType(typeof(IReadOnlyList<SubscriptionPlanDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<SubscriptionPlanDto>> Plans(CancellationToken cancellationToken) =>
        await db.SubscriptionPlans.AsNoTracking()
            .Join(db.RateLimitPolicies, p => p.RateLimitPolicyId, r => r.Id, (p, r) => new { p, r })
            .OrderBy(x => x.p.Id)
            .Select(x => new SubscriptionPlanDto(x.p.Id, x.p.Code, x.p.Name, x.p.MonthlyQuota, x.r.Algorithm, x.r.PermitLimit, x.r.WindowSeconds,
                x.p.IsActive))
            .ToListAsync(cancellationToken);
}
