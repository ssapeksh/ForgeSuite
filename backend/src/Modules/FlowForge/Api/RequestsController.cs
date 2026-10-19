using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.FlowForge.Api.Contracts;
using ForgeSuite.Modules.FlowForge.Domain;
using ForgeSuite.Modules.FlowForge.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.FlowForge.Api;

[ApiController]
[Route("api/requests")]
public sealed class RequestsController(FlowForgeDbContext dbContext, ICurrentUser currentUser, TimeProvider clock)
    : ControllerBase
{
    [HttpPost]
    [Authorize(Roles = Roles.Requester)]
    [ProducesResponseType(typeof(RequestResponseDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<RequestResponseDto>> Create(
        [FromBody] CreateRequestDto dto, CancellationToken cancellationToken)
    {
        var title = dto.Title?.Trim();
        var description = dto.Description?.Trim();

        if (string.IsNullOrWhiteSpace(title) || title.Length < 3)
            ModelState.AddModelError(nameof(dto.Title), "Title must contain at least 3 non-space characters.");

        if (string.IsNullOrWhiteSpace(description) || description.Length < 3)
            ModelState.AddModelError(nameof(dto.Description), "Description must contain at least 3 non-space characters.");

        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);

        var createdBy = await currentUser.GetUserIdAsync(cancellationToken);
        var request = new BusinessRequest(title!, description!, createdBy, clock);
        dbContext.BusinessRequests.Add(request);
        await dbContext.SaveChangesAsync(cancellationToken);

        var response = RequestResponseDto.FromEntity(request);
        return CreatedAtAction(nameof(GetById), new { id = request.Id }, response);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(RequestResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RequestResponseDto>> GetById(
        Guid id, CancellationToken cancellationToken)
    {
        var request = await dbContext.BusinessRequests.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

        return request is null ? NotFound() : Ok(RequestResponseDto.FromEntity(request));
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<RequestResponseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<RequestResponseDto>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = Paging.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (!Paging.IsValid(page, pageSize))
        {
            ModelState.AddModelError(nameof(pageSize),
                $"Page must be at least 1 and pageSize must be between 1 and {Paging.MaxPageSize}.");
            return ValidationProblem(ModelState);
        }

        var result = await dbContext.BusinessRequests.AsNoTracking()
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Select(x => new RequestResponseDto(x.Id, x.Title, x.Description, x.Status,
                x.CreatedBy, x.CreatedAtUtc, x.UpdatedAtUtc))
            .ToPagedResultAsync(page, pageSize, cancellationToken);

        return Ok(result);
    }
}
