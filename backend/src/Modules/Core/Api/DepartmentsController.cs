using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.Core.Api.Contracts;
using ForgeSuite.Modules.Core.Application;
using ForgeSuite.Modules.Core.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.Core.Api;

[ApiController]
[Route("api/org/departments")]
public sealed class DepartmentsController : ControllerBase
{
    /// <summary>The whole department tree, nested. Readable by any signed-in user.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<DepartmentNodeDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<DepartmentNodeDto>> GetTree([FromServices] CoreDbContext db, CancellationToken cancellationToken)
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
    public async Task<ActionResult<DepartmentDto>> GetById(int id, [FromServices] CoreDbContext db, CancellationToken cancellationToken)
    {
        var department = await db.Departments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        return department is null ? NotFound() : DepartmentDto.From(department);
    }

    [HttpPost]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(DepartmentDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DepartmentDto>> Create(
        CreateDepartmentDto dto, [FromServices] CreateDepartment useCase, CancellationToken cancellationToken)
    {
        var department = await useCase.HandleAsync(new CreateDepartmentCommand(dto.Code, dto.Name, dto.ParentDepartmentId), cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = department.Id }, DepartmentDto.From(department));
    }

    /// <summary>Rename and/or move. Moving under one of its own sub-departments returns 409 department.cycle.</summary>
    [HttpPut("{id:int}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(DepartmentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<DepartmentDto> Update(
        int id, UpdateDepartmentDto dto, [FromServices] UpdateDepartment useCase, CancellationToken cancellationToken) =>
        DepartmentDto.From(await useCase.HandleAsync(new UpdateDepartmentCommand(id, dto.Name, dto.ParentDepartmentId), cancellationToken));

    [HttpPost("{id:int}/deactivate")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(DepartmentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<DepartmentDto> Deactivate(int id, [FromServices] DeactivateDepartment useCase, CancellationToken cancellationToken) =>
        DepartmentDto.From(await useCase.HandleAsync(id, cancellationToken));
}
