using System.Globalization;
using System.Threading.RateLimiting;
using ForgeSuite.Modules.DevGate.Application;
using ForgeSuite.Modules.DevGate.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ForgeSuite.Modules.DevGate.Infrastructure.RateLimiting;

/// <summary>
/// One counter per client and limit (decision 4a): a client's keys share it, so rotating doesn't double the allowance;
/// the limit is part of the key, so a plan change starts a fresh counter on the very next request (the old one is
/// dropped once idle). Counters live in this API instance's memory: per instance, reset on restart (ADR-018).
/// </summary>
internal readonly record struct ClientLimitKey(Guid ClientId, RateLimitSpec Limit);

/// <summary>How each seeded policy (DB design M14) becomes a .NET limiter. None queue: over the limit is refused at once (decision 5a).</summary>
internal static class ClientLimiters
{
    public const int SlidingSegments = 6; // 60 s → six 10-second segments

    public static RateLimitPartition<ClientLimitKey> Partition(ClientLimitKey key) => key.Limit.Algorithm switch
    {
        RateLimitAlgorithm.FixedWindow => RateLimitPartition.GetFixedWindowLimiter(key, k => FixedWindow(k.Limit)),
        RateLimitAlgorithm.SlidingWindow => RateLimitPartition.GetSlidingWindowLimiter(key, k => SlidingWindow(k.Limit)),
        RateLimitAlgorithm.TokenBucket => RateLimitPartition.GetTokenBucketLimiter(key, k => TokenBucket(k.Limit)),
        _ => throw new InvalidOperationException($"No limiter for {key.Limit.Algorithm}."),
    };

    /// <summary>PermitLimit per window; the count resets when the window ends (a burst at a boundary can see up to twice the limit).</summary>
    public static FixedWindowRateLimiterOptions FixedWindow(RateLimitSpec limit) => new()
    {
        PermitLimit = limit.PermitLimit,
        Window = Window(limit),
        QueueLimit = 0,
    };

    /// <summary>The window slides in segments: permits used in a segment come back one window later, so no boundary bursts.</summary>
    public static SlidingWindowRateLimiterOptions SlidingWindow(RateLimitSpec limit) => new()
    {
        PermitLimit = limit.PermitLimit,
        Window = Window(limit),
        SegmentsPerWindow = SlidingSegments,
        QueueLimit = 0,
    };

    /// <summary>
    /// Bursts up to a whole window's allowance, refilled evenly at the same average rate: 3000 per 60 s is 50 tokens a
    /// second. When the limit doesn't divide into whole seconds, one token every window / limit.
    /// </summary>
    public static TokenBucketRateLimiterOptions TokenBucket(RateLimitSpec limit)
    {
        var (tokens, period) = limit.PermitLimit % limit.WindowSeconds == 0
            ? (limit.PermitLimit / limit.WindowSeconds, TimeSpan.FromSeconds(1))
            : (1, Window(limit) / limit.PermitLimit);
        return new TokenBucketRateLimiterOptions
        {
            TokenLimit = limit.PermitLimit,
            TokensPerPeriod = tokens,
            ReplenishmentPeriod = period,
            QueueLimit = 0,
        };
    }

    /// <summary>
    /// Whole seconds to wait, rounded up, at least 1. The limiter's own estimate when it gives one (fixed window and
    /// token bucket do; the fixed window says a whole window, an upper bound); otherwise when the next permits can come
    /// back: one segment for the sliding window.
    /// </summary>
    public static int RetryAfterSeconds(RateLimitLease lease, RateLimitSpec limit)
    {
        var wait = lease.TryGetMetadata(MetadataName.RetryAfter, out var after)
            ? after
            : limit.Algorithm switch
            {
                RateLimitAlgorithm.SlidingWindow => Window(limit) / SlidingSegments,
                RateLimitAlgorithm.TokenBucket => TokenBucket(limit).ReplenishmentPeriod,
                _ => Window(limit),
            };
        return Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds));
    }

    private static TimeSpan Window(RateLimitSpec limit) => TimeSpan.FromSeconds(limit.WindowSeconds);
}

/// <summary>
/// The <c>external-client</c> limiter policy. Runs after authorization, so it only ever counts accepted keys; a request
/// without one was refused before it got here (bad-key floods aren't limited here, decision 6a: the gateway's job).
/// </summary>
internal sealed class ClientRateLimitPolicy(ILogger<ClientRateLimitPolicy> logger) : IRateLimiterPolicy<ClientLimitKey>
{
    private static readonly ClientLimitKey NoClient = new(Guid.Empty, new RateLimitSpec(0, RateLimitAlgorithm.FixedWindow, 1, 1));

    public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected => RejectAsync;

    public RateLimitPartition<ClientLimitKey> GetPartition(HttpContext httpContext) =>
        httpContext.Features.Get<ExternalCaller>() is { } caller
            ? ClientLimiters.Partition(new ClientLimitKey(caller.ClientId, caller.RateLimit))
            : RateLimitPartition.GetNoLimiter(NoClient);

    private async ValueTask RejectAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var http = context.HttpContext;
        var caller = http.Features.Get<ExternalCaller>()!; // only callers with a key have a limiter that can refuse
        var limit = caller.RateLimit;
        var seconds = ClientLimiters.RetryAfterSeconds(context.Lease, limit);

        logger.LogInformation("API client {ClientId} is over its rate limit ({PermitLimit} per {WindowSeconds} s); retry after {RetryAfter} s",
            caller.ClientId, limit.PermitLimit, limit.WindowSeconds, seconds);

        http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        http.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        await http.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Too Many Requests",
                Detail = $"This client may make {limit.PermitLimit} requests per {limit.WindowSeconds} seconds. Try again in {seconds} seconds.",
                Extensions =
                {
                    ["code"] = "rate_limit.exceeded",
                    ["permitLimit"] = limit.PermitLimit,
                    ["windowSeconds"] = limit.WindowSeconds,
                    ["retryAfterSeconds"] = seconds,
                },
            },
        });
    }
}
