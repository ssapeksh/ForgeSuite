using System.Threading.RateLimiting;
using ForgeSuite.Modules.DevGate.Application;
using ForgeSuite.Modules.DevGate.Domain;
using ForgeSuite.Modules.DevGate.Infrastructure.RateLimiting;

namespace DevGate.UnitTests;

/// <summary>
/// P4-2 (ADR-018): how each seeded policy becomes a .NET limiter, and the Retry-After a refused caller is told. The
/// limiters run on real time, so these tests only look at what happens before any window can pass.
/// </summary>
public sealed class ClientRateLimitsTests
{
    private static readonly RateLimitSpec Basic = new(1, RateLimitAlgorithm.FixedWindow, 60, 60);
    private static readonly RateLimitSpec Standard = new(2, RateLimitAlgorithm.SlidingWindow, 600, 60);
    private static readonly RateLimitSpec Premium = new(3, RateLimitAlgorithm.TokenBucket, 3000, 60);

    private static RateLimiter LimiterFor(RateLimitSpec spec)
    {
        var key = new ClientLimitKey(Guid.NewGuid(), spec);
        return ClientLimiters.Partition(key).Factory(key);
    }

    [Theory]
    [MemberData(nameof(Seeded))]
    public void EveryPolicy_AllowsItsLimit_ThenRefusesAtOnce_WithoutQueueing(RateLimitSpec spec)
    {
        using var limiter = LimiterFor(spec);

        for (var i = 0; i < spec.PermitLimit; i++)
            Assert.True(limiter.AttemptAcquire().IsAcquired, $"request {i + 1} of {spec.PermitLimit}");

        using var refused = limiter.AttemptAcquire();
        Assert.False(refused.IsAcquired);
        Assert.Equal(0, limiter.GetStatistics()!.CurrentQueuedCount);
    }

    public static TheoryData<RateLimitSpec> Seeded => new() { Basic, Standard, Premium };

    [Fact]
    public void TheSlidingWindow_HasSixSegments_AndTheTokenBucket_RefillsEvenly()
    {
        Assert.Equal((600, TimeSpan.FromSeconds(60), 6), (ClientLimiters.SlidingWindow(Standard).PermitLimit,
            ClientLimiters.SlidingWindow(Standard).Window, ClientLimiters.SlidingWindow(Standard).SegmentsPerWindow));

        var bucket = ClientLimiters.TokenBucket(Premium);
        Assert.Equal((3000, 50, TimeSpan.FromSeconds(1)), (bucket.TokenLimit, bucket.TokensPerPeriod, bucket.ReplenishmentPeriod));

        // 100 per minute doesn't divide into whole seconds: one token every 0.6 s, the same average rate.
        var uneven = ClientLimiters.TokenBucket(new RateLimitSpec(9, RateLimitAlgorithm.TokenBucket, 100, 60));
        Assert.Equal((1, TimeSpan.FromMilliseconds(600)), (uneven.TokensPerPeriod, uneven.ReplenishmentPeriod));
    }

    // What .NET's limiters say themselves (characterisation: if an upgrade changes it, these show it).

    [Fact]
    public void TheFixedWindow_SaysAWholeWindow_AnUpperBound()
    {
        using var limiter = LimiterFor(Basic);
        Exhaust(limiter, Basic);

        using var refused = limiter.AttemptAcquire();
        Assert.True(refused.TryGetMetadata(MetadataName.RetryAfter, out var after));
        Assert.Equal(TimeSpan.FromSeconds(60), after);
        Assert.Equal(60, ClientLimiters.RetryAfterSeconds(refused, Basic));
    }

    [Fact]
    public void TheSlidingWindow_SaysNothing_SoTheCallerIsToldOneSegment()
    {
        using var limiter = LimiterFor(Standard);
        Exhaust(limiter, Standard);

        using var refused = limiter.AttemptAcquire();
        Assert.False(refused.TryGetMetadata(MetadataName.RetryAfter, out _));
        Assert.Equal(10, ClientLimiters.RetryAfterSeconds(refused, Standard));
    }

    [Fact]
    public void TheTokenBucket_SaysWhenTheNextTokenComes_RoundedUpToAWholeSecond()
    {
        using var limiter = LimiterFor(Premium);
        Exhaust(limiter, Premium);

        using var refused = limiter.AttemptAcquire();
        Assert.True(refused.TryGetMetadata(MetadataName.RetryAfter, out var after));
        Assert.InRange(after, TimeSpan.Zero, TimeSpan.FromSeconds(1));
        Assert.Equal(1, ClientLimiters.RetryAfterSeconds(refused, Premium));
    }

    private static void Exhaust(RateLimiter limiter, RateLimitSpec spec)
    {
        for (var i = 0; i < spec.PermitLimit; i++)
            limiter.AttemptAcquire().Dispose();
    }
}
