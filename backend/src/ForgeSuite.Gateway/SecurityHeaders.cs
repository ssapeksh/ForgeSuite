using Microsoft.Extensions.Options;

namespace ForgeSuite.Gateway;

/// <summary>The browser-security headers the gateway puts on every response (ADR-020).</summary>
public sealed class SecurityHeadersOptions
{
    public const string Section = "SecurityHeaders";

    /// <summary>The Content-Security-Policy for the web app and the API.</summary>
    public string ContentSecurityPolicy { get; set; } = "";

    /// <summary>
    /// Path prefixes whose responses keep their own CSP and framing rules: Keycloak (/auth) sets its own, and its login
    /// and admin pages would break under the web app's policy.
    /// </summary>
    public List<string> OwnPolicyPrefixes { get; set; } = [];
}

public static class SecurityHeaders
{
    /// <summary>
    /// Sets the headers just before the response starts, so they win over anything a destination sent (YARP copies the
    /// destination's headers first). Also drops "Server", which names the software behind the gateway.
    /// </summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) => app.Use((context, next) =>
    {
        var options = context.RequestServices.GetRequiredService<IOptions<SecurityHeadersOptions>>().Value;
        var ownPolicy = options.OwnPolicyPrefixes.Exists(prefix =>
            context.Request.Path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase));

        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.Remove("Server");
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            if (!ownPolicy)
            {
                headers.ContentSecurityPolicy = options.ContentSecurityPolicy;
                headers.XFrameOptions = "DENY";
                headers["Cross-Origin-Opener-Policy"] = "same-origin";
                headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
            }

            return Task.CompletedTask;
        });

        return next(context);
    });
}
