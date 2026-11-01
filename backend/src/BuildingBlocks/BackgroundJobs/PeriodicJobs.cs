using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ForgeSuite.BuildingBlocks.BackgroundJobs;

/// <summary>
/// One unit of periodic background work (ADR-016), e.g. expiring reservations. Runs in its own DI scope each time, so
/// it can use a DbContext like a request does. Returns how many items it handled (for the log).
/// </summary>
public interface IPeriodicJob
{
    Task<int> RunOnceAsync(int batchSize, CancellationToken cancellationToken);
}

/// <summary>Settings for one periodic job, bound from its configuration section (e.g. StockPilot:ReservationExpiry).</summary>
public sealed class PeriodicJobOptions
{
    /// <summary>False: the job doesn't run in this process (integration tests run it explicitly).</summary>
    public bool Enabled { get; set; } = true;

    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>The most items one run handles per batch; small batches keep each transaction short.</summary>
    public int BatchSize { get; set; } = 100;
}

public static class PeriodicJobRegistration
{
    /// <summary>
    /// Registers <typeparamref name="TJob"/> (scoped) and a hosted service that runs it once at start and then every
    /// Interval. <paramref name="section"/> names its settings; <paramref name="defaults"/> applies before them.
    /// </summary>
    public static IServiceCollection AddPeriodicJob<TJob>(this IServiceCollection services, string section, Action<PeriodicJobOptions> defaults)
        where TJob : class, IPeriodicJob
    {
        services.AddScoped<TJob>();
        services.AddOptions<PeriodicJobOptions>(section).Configure(defaults).BindConfiguration(section);
        services.AddHostedService(sp => ActivatorUtilities.CreateInstance<PeriodicJobService<TJob>>(sp, section));
        return services;
    }
}

/// <summary>
/// Hosts a periodic job inside the API process (ADR-016): a <see cref="PeriodicTimer"/> on the app's TimeProvider,
/// a fresh scope per run, and errors logged rather than thrown, so one bad run never stops the job or the API. On
/// shutdown the stopping token cancels the wait and any run in progress.
/// </summary>
internal sealed class PeriodicJobService<TJob>(
    string section, IServiceScopeFactory scopes, IOptionsMonitor<PeriodicJobOptions> options, TimeProvider clock,
    ILogger<PeriodicJobService<TJob>> logger) : BackgroundService
    where TJob : class, IPeriodicJob
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Get(section);
        if (!settings.Enabled)
        {
            logger.LogInformation("Background job {Job} is disabled ({Section}:Enabled = false).", typeof(TJob).Name, section);
            return;
        }

        try
        {
            await RunAsync(settings.BatchSize, stoppingToken);
            using var timer = new PeriodicTimer(settings.Interval, clock);
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await RunAsync(settings.BatchSize, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    private async Task RunAsync(int batchSize, CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var handled = await scope.ServiceProvider.GetRequiredService<TJob>().RunOnceAsync(batchSize, stoppingToken);
            if (handled > 0)
                logger.LogInformation("Background job {Job} handled {Count} item(s).", typeof(TJob).Name, handled);
        }
        catch (Exception e) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogError(e, "Background job {Job} failed; it runs again at the next interval.", typeof(TJob).Name);
        }
    }
}
