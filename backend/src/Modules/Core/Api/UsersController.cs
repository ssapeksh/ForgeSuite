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
[Route("api/users")]
public sealed class UsersController : ControllerBase
{
    [HttpGet]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(IReadOnlyList<UserDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<UserDto>> List([FromServices] CoreDbContext db, CancellationToken cancellationToken) =>
        await db.AppUsers.AsNoTracking().OrderBy(x => x.DisplayName)
            .Select(u => new UserDto(u.Id, u.ExternalSubjectId, u.DisplayName, u.Email, u.IsActive, u.LastSeenAtUtc))
            .ToListAsync(cancellationToken);

    [HttpGet("{id:guid}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserDto>> GetById(Guid id, [FromServices] CoreDbContext db, CancellationToken cancellationToken)
    {
        var user = await db.AppUsers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        return user is null ? NotFound() : UserDto.From(user);
    }

    /// <summary>Create a user before their first login, keyed by the token's "sub", so positions can be assigned.</summary>
    [HttpPost]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<UserDto>> PreProvision(
        PreProvisionUserDto dto, [FromServices] PreProvisionUser useCase, CancellationToken cancellationToken)
    {
        var user = await useCase.HandleAsync(new PreProvisionUserCommand(dto.ExternalSubjectId, dto.DisplayName, dto.Email), cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = user.Id }, UserDto.From(user));
    }

    /// <summary>The caller's profile, roles and active assignments (primary first). Any signed-in user.</summary>
    [HttpGet("me")]
    [ProducesResponseType(typeof(MeDto), StatusCodes.Status200OK)]
    public async Task<MeDto> Me([FromServices] ICurrentUser currentUser, [FromServices] CoreDbContext db, CancellationToken cancellationToken)
    {
        var userId = await currentUser.GetUserIdAsync(cancellationToken);
        var user = await db.AppUsers.AsNoTracking().SingleAsync(x => x.Id == userId, cancellationToken);

        var assignments = await (
            from a in db.PositionAssignments.AsNoTracking()
            join p in db.Positions.AsNoTracking() on a.PositionId equals p.Id
            join d in db.Departments.AsNoTracking() on p.DepartmentId equals d.Id
            where a.UserId == userId && a.EndsOnUtc == null
            orderby a.IsPrimary descending, a.Id
            select new MyAssignmentDto(a.Id, p.Id, p.Title, d.Id, d.Name, a.IsPrimary)).ToListAsync(cancellationToken);

        var roles = User.FindAll(ClaimNames.Role).Select(c => c.Value).Distinct().Order().ToList();
        return new MeDto(user.Id, user.DisplayName, user.Email, roles, assignments);
    }
}
