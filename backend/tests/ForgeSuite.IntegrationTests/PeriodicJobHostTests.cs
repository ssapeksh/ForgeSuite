using ForgeSuite.BuildingBlocks.BackgroundJobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ForgeSuite.IntegrationTests;

/// <summary>
/// Gate 3: the periodic-job host (ADR-016) that reservation expiry, the idempotency purge, SLA escalation and the usage
/// purge all run on. The scope (§6) asks background work to log failures and allow safe retries: one bad run is logged
/// with its exception, and the job runs again at the next interval. No API and no database: a job that fails once.
/// </summary>
public sealed class PeriodicJobHostTests
{
    [Fact]
    public async Task AFailingRun_IsLogged_AndTheJobRunsAgainAtTheNextInterval()
    {
        var logs = new CapturingLoggerProvider();
        var builder = new HostApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Logging.AddProvider(logs);
        builder.Services.AddSingleton(TimeProvider.System); // the API registers it in Program.cs
        builder.Services.AddSingleton<Runs>();
        builder.Services.AddPeriodicJob<FailsOnceJob>("Tests:FailsOnce", o => o.Interval = TimeSpan.FromMilliseconds(50));

        using var host = builder.Build();
        var runs = host.Services.GetRequiredService<Runs>();
        await host.StartAsync();
        for (var wait = 0; wait < 100 && runs.Count < 3; wait++)
            await Task.Delay(50);
        await host.StopAsync();

        Assert.True(runs.Count >= 3, $"ran {runs.Count} time(s)"); // the first run failed; the job kept going
        var failure = Assert.Single(logs.Lines, l => l.StartsWith("Error ", StringComparison.Ordinal));
        Assert.Contains("Background job FailsOnceJob failed; it runs again at the next interval.", failure);
        Assert.Contains("planted failure", failure); // the exception is in the log line too
        Assert.Contains(logs.Lines, l => l.Contains("Background job FailsOnceJob handled 1 item(s).", StringComparison.Ordinal));
    }

    public sealed class Runs
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public int Next() => Interlocked.Increment(ref _count);
    }

    public sealed class FailsOnceJob(Runs runs) : IPeriodicJob
    {
        public Task<int> RunOnceAsync(int batchSize, CancellationToken cancellationToken) =>
            runs.Next() == 1 ? throw new InvalidOperationException("planted failure") : Task.FromResult(1);
    }
}
