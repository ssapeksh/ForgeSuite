using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.Core.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace ForgeSuite.Modules.Core.Infrastructure.Identity;

/// <summary>
/// Decides <see cref="ActiveUserRequirement"/> (ADR-012): succeeds only for an Active account, or on an endpoint
/// marked <see cref="AllowInactiveUserAttribute"/>. Anything else, including a status this code doesn't know,
/// fails, so the gate fails closed.
/// </summary>
internal sealed class ActiveUserHandler(CurrentUser currentUser) : AuthorizationHandler<ActiveUserRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, ActiveUserRequirement requirement)
    {
        // Not signed in: leave it to RequireAuthenticatedUser, which turns this into a 401 challenge.
        if (context.User.Identity?.IsAuthenticated != true)
            return;

        var http = context.Resource as HttpContext;
        if (http?.GetEndpoint()?.Metadata.GetMetadata<AllowInactiveUserAttribute>() is not null)
        {
            context.Succeed(requirement);
            return;
        }

        if (context.User.FindFirst(ClaimNames.Subject) is null)
        {
            context.Fail(new AuthorizationFailureReason(this, "The token has no 'sub' claim."));
            return;
        }

        var status = await currentUser.GetStatusAsync(http?.RequestAborted ?? CancellationToken.None);
        if (status == UserStatus.Active)
            context.Succeed(requirement);
        else
            context.Fail(new InactiveUserFailureReason(this, status));
    }
}

/// <summary>Why the gate said no; carries the status so the 403 can tell the client what to show.</summary>
internal sealed class InactiveUserFailureReason(IAuthorizationHandler handler, UserStatus status)
    : AuthorizationFailureReason(handler, $"Your account is {status}.")
{
    public UserStatus Status { get; } = status;
}

/// <summary>
/// Turns a gate failure into ProblemDetails <c>403 user.not_active</c> with the account's <c>accountStatus</c>, so a
/// client can show "awaiting approval" instead of a bare 403. Not "status": ProblemDetails already uses that name for
/// the HTTP status code. Every other outcome goes to the framework's default handler.
/// </summary>
internal sealed class ActiveUserResultHandler(IProblemDetailsService problemDetails) : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        var inactive = authorizeResult.Forbidden
            ? authorizeResult.AuthorizationFailure?.FailureReasons.OfType<InactiveUserFailureReason>().FirstOrDefault()
            : null;
        if (inactive is null)
        {
            await _default.HandleAsync(next, context, policy, authorizeResult);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await problemDetails.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "Forbidden",
                Detail = inactive.Status switch
                {
                    UserStatus.Pending => "Your account is waiting for an administrator to approve it.",
                    UserStatus.Rejected => "Your registration was not approved.",
                    UserStatus.Deactivated => "Your account has been deactivated.",
                    _ => "Your account is not active.",
                },
                Extensions = { ["code"] = "user.not_active", ["accountStatus"] = inactive.Status.ToString() },
            },
        });
    }
}
