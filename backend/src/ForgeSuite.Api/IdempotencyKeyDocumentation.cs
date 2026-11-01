using ForgeSuite.BuildingBlocks.Idempotency;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ForgeSuite.Api;

/// <summary>
/// Adds the required Idempotency-Key header (ADR-005) to every operation marked [Idempotent], so the OpenAPI document,
/// and the web client's types generated from it, show it.
/// </summary>
internal static class IdempotencyKeyDocumentation
{
    public static Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (!context.Description.ActionDescriptor.EndpointMetadata.OfType<IIdempotentEndpointMetadata>().Any())
            return Task.CompletedTask;

        operation.Parameters ??= [];
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = IdempotencyKey.HeaderName,
            In = ParameterLocation.Header,
            Required = true,
            Description = "A new unique value (e.g. a UUID) per action. Retrying with the same key replays the first response "
                          + "instead of applying the change again; reusing it for a different request is 422.",
            Schema = new OpenApiSchema { Type = JsonSchemaType.String, MinLength = 1, MaxLength = IdempotencyRecord.KeyMaxLength },
        });
        return Task.CompletedTask;
    }
}
