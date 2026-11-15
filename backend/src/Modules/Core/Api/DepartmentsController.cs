using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Http;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.Core.Api.Contracts;
using ForgeSuite.Modules.Core.Application;
using ForgeSuite.Modules.Core.Domain;
using ForgeSuite.Modules.Core.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.Core.Api;

/// <summary>
/// The department tree (ADR-009). Edits are optimistic since P6-4b (ADR-004 amendment): PUT needs If-Match (428 without,
/// 412 when stale); deactivate and reactivate check it when sent.
/// </summary>
[ApiController]
[Route("api/org/departments")]
public sealed class DepartmentsController(CoreDbContext db) : ControllerBase
{
    /// <summary>The whole department tree, nested. Readable by any signed-in user.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<DepartmentNodeDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<DepartmentNodeDto>> GetTree(CancellationToken cancellationToken)
    {
        var all = await db.Departments.AsNoTracking().OrderBy(x => x.Code).ToListAsync(cancellationToken);
        var byParent = all.ToLookup(x => x.ParentDepartmentId);

        // Build the tree in memory from the flat adjacency list: O(n) with the lookup.
        IReadOnlyList<DepartmentNodeDto> ChildrenOf(int? parentId) =>
            byParent[parentId].Select(d => new DepartmentNodeDto(d.Id, d.Code, d.Name, d.IsActive, ChildrenOf(d.Id))).ToList();

        return ChildrenOf(null);
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(DepartmentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DepartmentDto>> GetById(int id, CancellationToken cancellationToken) =>
        await FindAsync(id, cancellationToken) is { } dto ? WithETag(dto) : NotFound();

    [HttpPost]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(DepartmentDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DepartmentDto>> Create(
        CreateDepartmentDto dto, [FromServices] CreateDepartment useCase, CancellationToken cancellationToken)
    {
        var department = await useCase.HandleAsync(new CreateDepartmentCommand(dto.Code, dto.Name, dto.ParentDepartmentId), cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = department.Id }, WithETag(await SavedAsync(department.Id, cancellationToken)));
    }

    /// <summary>Rename and/or move. Needs If-Match. Moving under one of its own sub-departments returns 409 department.cycle.</summary>
    [HttpPut("{id:int}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(DepartmentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<DepartmentDto> Update(int id, UpdateDepartmentDto dto, [FromServices] UpdateDepartment useCase, CancellationToken cancellationToken)
    {
        await useCase.HandleAsync(new UpdateDepartmentCommand(id, dto.Name, dto.ParentDepartmentId, Request.RequiredIfMatch()), cancellationToken);
        return WithETag(await SavedAsync(id, cancellationToken));
    }

    /// <summary>Only with no active sub-departments and no active positions (409 otherwise). If-Match checked when sent.</summary>
    [HttpPost("{id:int}/deactivate")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(DepartmentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    public async Task<DepartmentDto> Deactivate(int id, [FromServices] DeactivateDepartment useCase, CancellationToken cancellationToken)
    {
        await useCase.HandleAsync(id, Request.OptionalIfMatch(), cancellationToken);
        return WithETag(await SavedAsync(id, cancellationToken));
    }

    /// <summary>Back in use (P6-4b). Its parent must be active (409 department.parent_inactive). If-Match checked when sent.</summary>
    [HttpPost("{id:int}/reactivate")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(DepartmentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    public async Task<DepartmentDto> Reactivate(int id, [FromServices] ReactivateDepartment useCase, CancellationToken cancellationToken)
    {
        await useCase.HandleAsync(id, Request.OptionalIfMatch(), cancellationToken);
        return WithETag(await SavedAsync(id, cancellationToken));
    }

    private DepartmentDto WithETag(DepartmentDto dto)
    {
        Response.SetETag(dto.ETag);
        return dto;
    }

    private Task<DepartmentDto?> FindAsync(int id, CancellationToken cancellationToken) =>
        Project(db.Departments.AsNoTracking().Where(x => x.Id == id)).SingleOrDefaultAsync(cancellationToken);

    private async Task<DepartmentDto> SavedAsync(int id, CancellationToken cancellationToken) =>
        await FindAsync(id, cancellationToken) ?? throw new InvalidOperationException($"Department {id} was saved but can't be read back.");

    /// <summary>With the names of who created and last changed it (left joins: the system has no user row).</summary>
    private IQueryable<DepartmentDto> Project(IQueryable<Department> departments) =>
        from d in departments
        join c in db.AppUsers on d.CreatedBy equals c.Id into creators
        from c in creators.DefaultIfEmpty()
        join m in db.AppUsers on d.UpdatedBy equals m.Id into changers
        from m in changers.DefaultIfEmpty()
        select new DepartmentDto(d.Id, d.Code, d.Name, d.ParentDepartmentId, d.IsActive, d.CreatedBy, c == null ? null : c.DisplayName,
            d.UpdatedBy, m == null ? null : m.DisplayName, EntityTag.Format(EF.Property<byte[]>(d, RowVersionExtensions.PropertyName)));
}
