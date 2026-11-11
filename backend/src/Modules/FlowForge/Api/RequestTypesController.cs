using ForgeSuite.Modules.FlowForge.Api.Contracts;
using ForgeSuite.Modules.FlowForge.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.FlowForge.Api;

/// <summary>
/// The kinds of request someone can raise (P6-2 decision 1a): reference data, seeded by the migration. The request form
/// reads it to offer the types and to know which need stock lines (ADR-008).
/// </summary>
[ApiController]
public sealed class RequestTypesController(FlowForgeDbContext dbContext) : ControllerBase
{
    [HttpGet("api/request-types")]
    [ProducesResponseType(typeof(IReadOnlyList<RequestTypeDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<RequestTypeDto>> List(CancellationToken cancellationToken) =>
        await dbContext.RequestTypes.AsNoTracking()
            .Where(x => x.IsActive)
            .OrderBy(x => x.Id)
            .Select(x => new RequestTypeDto(x.Code, x.Name, x.RequiresStock))
            .ToListAsync(cancellationToken);
}
