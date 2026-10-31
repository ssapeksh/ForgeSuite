using ForgeSuite.Modules.StockPilot.Api.Contracts;
using ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.StockPilot.Api;

/// <summary>
/// The lists forms pick from: units of measure, product categories, adjustment reasons. Seeded by the migration and
/// read-only for now (P2-1 decision 2a). Inactive entries are included, flagged, so old records still show their label.
/// </summary>
[ApiController]
public sealed class ReferenceDataController(StockPilotDbContext db) : ControllerBase
{
    [HttpGet("api/units-of-measure")]
    [ProducesResponseType(typeof(IReadOnlyList<UnitOfMeasureDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<UnitOfMeasureDto>> UnitsOfMeasure(CancellationToken cancellationToken) =>
        await db.UnitsOfMeasure.AsNoTracking().OrderBy(x => x.Id)
            .Select(x => new UnitOfMeasureDto(x.Id, x.Code, x.Name, x.AllowsFractions, x.IsActive))
            .ToListAsync(cancellationToken);

    [HttpGet("api/product-categories")]
    [ProducesResponseType(typeof(IReadOnlyList<ReferenceItemDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<ReferenceItemDto>> ProductCategories(CancellationToken cancellationToken) =>
        await db.ProductCategories.AsNoTracking().OrderBy(x => x.Name)
            .Select(x => new ReferenceItemDto(x.Id, x.Code, x.Name, x.IsActive))
            .ToListAsync(cancellationToken);

    [HttpGet("api/adjustment-reasons")]
    [ProducesResponseType(typeof(IReadOnlyList<ReferenceItemDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<ReferenceItemDto>> AdjustmentReasons(CancellationToken cancellationToken) =>
        await db.AdjustmentReasons.AsNoTracking().OrderBy(x => x.Id)
            .Select(x => new ReferenceItemDto(x.Id, x.Code, x.Name, x.IsActive))
            .ToListAsync(cancellationToken);
}
