using ForgeSuite.BuildingBlocks.Identity;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ForgeSuite.Api;

/// <summary>
/// The external API's own OpenAPI document, /openapi/external.json (ADR-018, decision 7a): only [ExternalApi]
/// endpoints, the X-Api-Key security scheme, and the answers the key, scope and rate-limit checks can give. The web
/// app's document (v1) never lists these, so its generated types and contract snapshot stay as they are.
/// </summary>
internal static class ExternalApiDocumentation
{
    public static bool Includes(Microsoft.AspNetCore.Mvc.ApiExplorer.ApiDescription description) =>
        description.GroupName == ExternalApi.DocumentName;

    public static Task TransformDocumentAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Info = new OpenApiInfo
        {
            Title = "ForgeSuite external API",
            Version = "v1",
            Description = $"For applications, not people: send your API key in the {ExternalApi.HeaderName} header (never in the URL). "
                          + "Each client has scopes and a rate limit; GET /external/v1/whoami shows yours.",
        };
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[ExternalApi.Scheme] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = ExternalApi.HeaderName,
            Description = "fsk_{keyId}_{secret}, issued by a ForgeSuite administrator and shown once (ADR-006).",
        };
        document.Security ??= [];
        document.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(ExternalApi.Scheme, document)] = [] });
        return Task.CompletedTask;
    }

    public static Task TransformOperationAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        operation.Responses ??= new OpenApiResponses();
        operation.Responses.TryAdd("400", new OpenApiResponse
        {
            Description = "Invalid input, or the key was sent in the URL (ProblemDetails, code api_key.in_query: rotate that key).",
        });
        operation.Responses.TryAdd("401", new OpenApiResponse
        {
            Description = $"No {ExternalApi.HeaderName}, or a key that is malformed, unknown, revoked or expired, or whose client is "
                          + "deactivated (ProblemDetails, code api_key.invalid; the reason isn't disclosed).",
        });
        if (context.Description.ActionDescriptor.EndpointMetadata.OfType<RequireScopeAttribute>().Any())
            operation.Responses.TryAdd("403", new OpenApiResponse
            {
                Description = "The client lacks a scope this needs (ProblemDetails, code scope.missing, requiredScopes).",
            });
        operation.Responses.TryAdd("429", new OpenApiResponse
        {
            Description = "Over the client's rate limit (ProblemDetails, code rate_limit.exceeded). Retry-After says how many seconds to wait.",
        });
        return Task.CompletedTask;
    }
}
