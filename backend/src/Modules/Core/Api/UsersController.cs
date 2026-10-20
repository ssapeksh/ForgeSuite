using ForgeSuite.BuildingBlocks.Http;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.Core.Api.Contracts;
using ForgeSuite.Modules.Core.Application;
using ForgeSuite.Modules.Core.Domain;
using ForgeSuite.Modules.Core.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.Core.Api;

[ApiController]
[Route("api/users")]
public sealed class UsersController : ControllerBase
{
    /// <summary>All users, or only those with <paramref name="status"/> (e.g. <c>?status=Pending</c> for new registrations).</summary>
    [HttpGet]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(IReadOnlyList<UserDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<UserDto>> List(
        [FromQuery] UserStatus? status, [FromServices] CoreDbContext db, CancellationToken cancellationToken)
    {
        var query = db.AppUsers.AsNoTracking();
        if (status is { } wanted)
            query = query.Where(x => x.Status == wanted);

        var users = await query.OrderBy(x => x.DisplayName).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        return users.Select(UserDto.From).ToList();
    }

    [HttpGet("{id:guid}")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserDto>> GetById(Guid id, [FromServices] CoreDbContext db, CancellationToken cancellationToken)
    {
        var user = await db.AppUsers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        return user is null ? NotFound() : WithETag(UserDto.From(user));
    }

    /// <summary>Create a user before their first login, keyed by the token's "sub", so positions can be assigned. Starts Active.</summary>
    [HttpPost]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<UserDto>> PreProvision(
        PreProvisionUserDto dto, [FromServices] PreProvisionUser useCase, CancellationToken cancellationToken)
    {
        var user = await useCase.HandleAsync(new PreProvisionUserCommand(dto.ExternalSubjectId, dto.DisplayName, dto.Email), cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = user.Id }, WithETag(UserDto.From(user)));
    }

    /// <summary>Pending or Rejected → Active. Optional body <c>{ "positionId": 12 }</c> assigns that position in the same step.</summary>
    [HttpPost("{id:guid}/approve")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    public async Task<UserDto> Approve(
        Guid id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ApproveUserDto? dto, [FromServices] ChangeUserStatus useCase,
        CancellationToken cancellationToken) =>
        WithETag(UserDto.From(await useCase.ApproveAsync(id, dto?.PositionId, Request.OptionalIfMatch(), cancellationToken)));

    /// <summary>Pending → Rejected. Body <c>{ "reason": "…" }</c> is required (400 user.reason_required).</summary>
    [HttpPost("{id:guid}/reject")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    public async Task<UserDto> Reject(
        Guid id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] UserStatusReasonDto? dto, [FromServices] ChangeUserStatus useCase,
        CancellationToken cancellationToken) =>
        WithETag(UserDto.From(await useCase.RejectAsync(id, dto?.Reason, Request.OptionalIfMatch(), cancellationToken)));

    /// <summary>Active → Deactivated. Body <c>{ "reason": "…" }</c> is required. Their positions stop receiving approvals.</summary>
    [HttpPost("{id:guid}/deactivate")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    public async Task<UserDto> Deactivate(
        Guid id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] UserStatusReasonDto? dto, [FromServices] ChangeUserStatus useCase,
        CancellationToken cancellationToken) =>
        WithETag(UserDto.From(await useCase.DeactivateAsync(id, dto?.Reason, Request.OptionalIfMatch(), cancellationToken)));

    /// <summary>Deactivated → Active.</summary>
    [HttpPost("{id:guid}/reactivate")]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    public async Task<UserDto> Reactivate(Guid id, [FromServices] ChangeUserStatus useCase, CancellationToken cancellationToken) =>
        WithETag(UserDto.From(await useCase.ReactivateAsync(id, Request.OptionalIfMatch(), cancellationToken)));

    /// <summary>
    /// The caller's profile, account status, roles and active assignments (primary first). Any signed-in user,
    /// including one whose account isn't Active yet: this is how a client learns "awaiting approval" (ADR-012).
    /// </summary>
    [HttpGet("me")]
    [AllowInactiveUser]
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
        return new MeDto(user.Id, user.DisplayName, user.Email, user.Status, roles, assignments);
    }

    private UserDto WithETag(UserDto dto)
    {
        Response.SetETag(dto.ETag);
        return dto;
    }
}
