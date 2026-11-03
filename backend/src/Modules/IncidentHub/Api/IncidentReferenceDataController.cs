using ForgeSuite.Modules.IncidentHub.Api.Contracts;
using ForgeSuite.Modules.IncidentHub.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.IncidentHub.Api;

/// <summary>
/// Incident categories, SLA policies and escalation levels. Seeded by the migration and read-only for now (ADR-017
/// decision 8a). Inactive or disabled entries are included, flagged, so old incidents still show their label.
/// </summary>
[ApiController]
public sealed class IncidentReferenceDataController(IncidentHubDbContext db) : ControllerBase
{
    [HttpGet("api/incident-categories")]
    [ProducesResponseType(typeof(IReadOnlyList<IncidentCategoryDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<IncidentCategoryDto>> Categories(CancellationToken cancellationToken) =>
        await db.IncidentCategories.AsNoTracking().OrderBy(x => x.Name)
            .Select(x => new IncidentCategoryDto(x.Id, x.Code, x.Name, x.IsActive))
            .ToListAsync(cancellationToken);

    [HttpGet("api/sla-policies")]
    [ProducesResponseType(typeof(IReadOnlyList<SlaPolicyDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<SlaPolicyDto>> SlaPolicies(CancellationToken cancellationToken) =>
        await db.SlaPolicies.AsNoTracking().OrderBy(x => x.Priority).ThenBy(x => x.CategoryId)
            .Select(x => new SlaPolicyDto(x.Id, x.Priority, x.CategoryId, x.ResponseTargetMinutes, x.ResolutionTargetMinutes, x.IsEnabled,
                x.EffectiveFromUtc))
            .ToListAsync(cancellationToken);

    [HttpGet("api/escalation-levels")]
    [ProducesResponseType(typeof(IReadOnlyList<EscalationLevelDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<EscalationLevelDto>> EscalationLevels(CancellationToken cancellationToken) =>
        await db.EscalationLevels.AsNoTracking().OrderBy(x => x.Stage)
            .Select(x => new EscalationLevelDto(x.Id, x.Stage, x.Name, x.TriggerPercent, x.IsActive))
            .ToListAsync(cancellationToken);
}
