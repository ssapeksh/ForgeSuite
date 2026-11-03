using ForgeSuite.BuildingBlocks.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ForgeSuite.Api;

/// <summary>
/// Adds 401 and 403 to every operation the authorization policies can refuse (Gate 2), instead of a
/// [ProducesResponseType] for each on every action, which would be noisy and drift. Existing entries are kept.
/// </summary>
internal static class AuthResponsesDocumentation
{
    public static Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        if (metadata.OfType<IAllowAnonymous>().Any())
            return Task.CompletedTask;

        operation.Responses ??= new OpenApiResponses();
        operation.Responses.TryAdd("401", new OpenApiResponse
        {
            Description = "No token, or one that is invalid or expired (ADR-001).",
        });

        // The active-user gate (ADR-012) can refuse anything not marked [AllowInactiveUser]; a role can refuse the rest.
        var needsRole = metadata.OfType<IAuthorizeData>().Any(a => !string.IsNullOrEmpty(a.Roles));
        if (needsRole || !metadata.OfType<AllowInactiveUserAttribute>().Any())
            operation.Responses.TryAdd("403", new OpenApiResponse
            {
                Description = "The account isn't active (ProblemDetails, code user.not_active, ADR-012) or lacks the role this needs.",
            });

        return Task.CompletedTask;
    }
}
