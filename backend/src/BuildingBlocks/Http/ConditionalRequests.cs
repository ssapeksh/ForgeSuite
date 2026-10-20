using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Domain;
using Microsoft.AspNetCore.Http;

namespace ForgeSuite.BuildingBlocks.Http;

/// <summary>ETag / If-Match plumbing for controllers (ADR-004).</summary>
public static class ConditionalRequests
{
    /// <summary>The request's If-Match, or null when it wasn't sent.</summary>
    public static IfMatch? OptionalIfMatch(this HttpRequest request) => IfMatch.Parse(request.Headers.IfMatch.ToString());

    /// <summary>The request's If-Match; 428 concurrency.if_match_required when it wasn't sent.</summary>
    public static IfMatch RequiredIfMatch(this HttpRequest request) =>
        request.OptionalIfMatch()
        ?? throw new DomainPreconditionRequiredException("concurrency.if_match_required",
            "Send If-Match with the ETag from your last GET, so this change can't overwrite someone else's.");

    public static void SetETag(this HttpResponse response, string entityTag) => response.Headers.ETag = entityTag;
}
