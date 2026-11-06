using System.Threading.Channels;
using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.DevGate.Api;
using ForgeSuite.Modules.DevGate.Api.Contracts;
using ForgeSuite.Modules.DevGate.Application;
using ForgeSuite.Modules.DevGate.Domain;
using ForgeSuite.Modules.DevGate.Infrastructure.Usage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DevGate.UnitTests;

/// <summary>P4-3: what a call counts, the quota period, batching, the buffer's limit and the report's days.</summary>
public sealed class UsageTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 6, 10, 0, 0, TimeSpan.Zero);

    private static ApiUsageRecord Record(int status = 200) =>
        new(Guid.NewGuid(), Guid.NewGuid(), "GET", "external/v1/whoami", status, 12, Now);

    [Theory]
    [InlineData(200, 1)]
    [InlineData(403, 1)] // served: the client asked for something it may not have
    [InlineData(500, 1)]
    [InlineData(429, 0)] // refused by the rate limit: not use (decision 4a)
    public void ACall_CountsOneUnit_UnlessTheRateLimitRefusedIt(int status, int units) =>
        Assert.Equal(units, Record(status).Units);

    [Fact]
    public void TheQuotaMonth_IsTheCalendarMonthInUtc()
    {
        // 1 Dec, 03:00 in India is still 30 Nov in UTC.
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero),
            UsagePeriod.MonthStart(new DateTimeOffset(2026, 12, 1, 3, 0, 0, TimeSpan.FromHours(5.5))));
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero),
            UsagePeriod.MonthStart(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void PercentUsed_HasOneDecimal_AndNoneForAnUnlimitedPlan()
    {
        Assert.Equal(12.3m, UsagePeriod.PercentUsed(1_234, 10_000));
        Assert.Equal(150m, UsagePeriod.PercentUsed(15_000, 10_000)); // over the quota is reported, not refused
        Assert.Null(UsagePeriod.PercentUsed(1_234, null));
    }

    [Fact]
    public void ALongRouteOrMethod_IsCutToItsColumn()
    {
        var record = new ApiUsageRecord(Guid.NewGuid(), null, "VERYLONGMETHOD", new string('r', 300), 200, -5, Now);

        Assert.Equal((10, 200, 0), (record.HttpMethod.Length, record.RouteTemplate.Length, record.DurationMs));
    }

    [Fact]
    public async Task ABatch_EndsWhenFull()
    {
        var channel = Channel.CreateUnbounded<int>();
        for (var i = 0; i < 7; i++)
            channel.Writer.TryWrite(i);

        var batch = await UsageBatches.ReadBatchAsync(channel.Reader, size: 5, TimeSpan.FromMinutes(1), CancellationToken.None);

        Assert.Equal([0, 1, 2, 3, 4], batch); // without waiting the minute
    }

    [Fact]
    public async Task ABatch_EndsWhenTheIntervalPasses_WithWhatArrived()
    {
        var channel = Channel.CreateUnbounded<int>();
        channel.Writer.TryWrite(1);
        channel.Writer.TryWrite(2);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var batch = await UsageBatches.ReadBatchAsync(channel.Reader, size: 500, TimeSpan.FromMilliseconds(100), CancellationToken.None);

        Assert.Equal([1, 2], batch);
        Assert.InRange(watch.Elapsed, TimeSpan.FromMilliseconds(80), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Shutdown_HandsOverWhatWasRead()
    {
        var channel = Channel.CreateUnbounded<int>();
        channel.Writer.TryWrite(1);
        using var stopping = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        var batch = await UsageBatches.ReadBatchAsync(channel.Reader, size: 500, TimeSpan.FromMinutes(1), stopping.Token);

        Assert.Equal([1], batch); // no exception, nothing lost
    }

    [Fact]
    public void AFullBuffer_DropsAndCounts_InsteadOfWaiting()
    {
        var recorder = new UsageRecorder(new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new UsageWriterOptions { Capacity = 3 }), NullLogger<UsageRecorder>.Instance);

        var accepted = Enumerable.Range(0, 5).Count(_ => recorder.TryRecord(Record()));

        Assert.Equal((3, 2L), (accepted, recorder.Dropped));
    }

    [Fact]
    public void TheReport_ListsEveryDay_WithZerosWhereNothingHappened()
    {
        var busy = new UsageDayDto(new DateOnly(2026, 11, 3), 5, 4, 3, 1, 1, 0, 20, 40);

        var days = UsageQueries.FillDays(new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 4), [busy]);

        Assert.Equal([0, 5, 0], days.Select(d => d.Requests));
        Assert.Equal(new DateOnly(2026, 11, 4), days[^1].Date);
    }

    [Fact]
    public void TheRange_DefaultsToThirtyDays_AndRefusesBackwardsOrLongerThanNinety()
    {
        Assert.Equal((Now.AddDays(-30), Now), UsageQueries.Range(null, null, Now));
        Assert.Equal("usage.range_invalid", Assert.Throws<DomainValidationException>(() => UsageQueries.Range(Now, Now.AddDays(-1), Now)).Code);
        Assert.Equal("usage.range_invalid", Assert.Throws<DomainValidationException>(() => UsageQueries.Range(Now.AddDays(-91), Now, Now)).Code);
        Assert.Equal((Now.AddDays(-90), Now), UsageQueries.Range(Now.AddDays(-90), Now, Now));
    }
}
