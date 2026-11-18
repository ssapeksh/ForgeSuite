using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;

namespace ForgeSuite.Gateway;

/// <summary>A fixed-window limit per client IP address (RateLimits:ExternalPerIp).</summary>
public sealed class PerIpLimitOptions
{
    public const string Section = "RateLimits:ExternalPerIp";

    public int PermitLimit { get; set; } = 120;

    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(1);
}

public static class GatewayRateLimits
{
    /// <summary>The route policy (ReverseProxy:Routes:external:RateLimiterPolicy).</summary>
    public const string ExternalPerIp = "external-per-ip";

    /// <summary>
    /// Per-IP limits for the external API (ADR-018 left them to the gateway): they also count calls with bad or missing
    /// keys, which the API's per-client limits can't see. Behind Docker Desktop's NAT every caller on the host shares one
    /// address, so locally this behaves like one shared limit.
    /// </summary>
    public static IServiceCollection AddGatewayRateLimits(this IServiceCollection services)
    {
        services.AddOptions<PerIpLimitOptions>().BindConfiguration(PerIpLimitOptions.Section);
        return services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    context.HttpContext.Response.Headers.RetryAfter =
                        ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                return ValueTask.CompletedTask;
            };
            options.AddPolicy(ExternalPerIp, http =>
            {
                var limit = http.RequestServices.GetRequiredService<IOptions<PerIpLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(
                    http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = limit.PermitLimit, Window = limit.Window, QueueLimit = 0 });
            });
        });
    }
}
