using System.Diagnostics;
using System.Threading.Channels;
using ForgeSuite.BuildingBlocks.BackgroundJobs;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.DevGate.Application;
using ForgeSuite.Modules.DevGate.Domain;
using ForgeSuite.Modules.DevGate.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ForgeSuite.Modules.DevGate.Infrastructure.Usage;

/// <summary>
/// The usage buffer (P4-3 decision 2a): a bounded channel, one per API instance. Writing a batch uses its own DI scope
/// (a fresh DbContext), is retried once, and on a second failure is dropped and counted: usage is telemetry, and
/// holding records forever while the database is down would only move the problem into memory.
/// </summary>
internal sealed class UsageRecorder(IServiceScopeFactory scopes, IOptions<UsageWriterOptions> options, ILogger<UsageRecorder> logger)
    : IUsageRecorder
{
    private readonly Channel<ApiUsageRecord> _buffer = Channel.CreateBounded<ApiUsageRecord>(
        new BoundedChannelOptions(options.Value.Capacity) { FullMode = BoundedChannelFullMode.Wait });

    private long _dropped;

    public ChannelReader<ApiUsageRecord> Reader => _buffer.Reader;

    public long Dropped => Interlocked.Read(ref _dropped);

    public bool TryRecord(ApiUsageRecord record)
    {
        // With FullMode = Wait, TryWrite never waits: it says false when the buffer is full.
        if (_buffer.Writer.TryWrite(record))
            return true;
        CountDropped(1, "the buffer is full");
        return false;
    }

    public async Task<int> FlushAsync(CancellationToken cancellationToken)
    {
        var batch = new List<ApiUsageRecord>();
        while (_buffer.Reader.TryRead(out var record))
            batch.Add(record);
        await WriteAsync(batch, cancellationToken);
        return batch.Count;
    }

    public async Task WriteAsync(IReadOnlyList<ApiUsageRecord> batch, CancellationToken cancellationToken)
    {
        if (batch.Count == 0)
            return;

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<DevGateDbContext>();
                db.ApiUsageRecords.AddRange(batch);
                await db.SaveChangesAsync(cancellationToken);
                return;
            }
            catch (Exception error) when (attempt == 1 && error is not OperationCanceledException)
            {
                logger.LogWarning(error, "Writing {Count} API usage records failed; retrying once.", batch.Count);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogWarning(error, "Writing {Count} API usage records failed twice.", batch.Count);
            }
        }

        CountDropped(batch.Count, "the database refused them twice");
    }

    private void CountDropped(int count, string why)
    {
        var total = Interlocked.Add(ref _dropped, count);
        // Not a line per record: the first loss, then one line per thousand.
        if (total - count == 0 || total / 1000 != (total - count) / 1000)
            logger.LogWarning("Dropped {Count} API usage record(s): {Why} ({Total} dropped since start).", count, why, total);
    }
}

/// <summary>
/// Saves buffered usage in batches: up to BatchSize records, or what arrived within FlushInterval of the first one.
/// On shutdown it writes the batch in hand and whatever is still buffered (bounded to a few seconds).
/// </summary>
internal sealed class UsageWriterService(UsageRecorder recorder, IOptions<UsageWriterOptions> options, ILogger<UsageWriterService> logger)
    : BackgroundService
{
    private static readonly TimeSpan ShutdownBudget = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            logger.LogInformation("The API usage writer is disabled ({Section}:Enabled = false); usage stays buffered.", UsageWriterOptions.Section);
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var batch = await UsageBatches.ReadBatchAsync(recorder.Reader, settings.BatchSize, settings.FlushInterval, stoppingToken);
            if (stoppingToken.IsCancellationRequested)
            {
                await ShutDownAsync(batch);
                return;
            }

            await recorder.WriteAsync(batch, CancellationToken.None); // a write in progress finishes even if shutdown starts
        }

        await ShutDownAsync([]);
    }

    private async Task ShutDownAsync(List<ApiUsageRecord> inHand)
    {
        using var budget = new CancellationTokenSource(ShutdownBudget);
        try
        {
            await recorder.WriteAsync(inHand, budget.Token);
            await recorder.FlushAsync(budget.Token);
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("API usage still buffered at shutdown wasn't written within {Seconds} s.", ShutdownBudget.TotalSeconds);
        }
    }
}

/// <summary>
/// Records every external call made with an accepted key (P4-3 decisions 1a, 3a). It wraps authentication,
/// authorization and the rate limiter, so 403 and 429 answers are seen too; a call without an accepted key (401, 400 for
/// a key in the URL) has no caller and isn't recorded. The route is the endpoint's template, never the URL.
/// </summary>
internal sealed class UsageRecordingMiddleware(RequestDelegate next, IUsageRecorder recorder, TimeProvider clock)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var endpoint = context.GetEndpoint() as RouteEndpoint;
        if (endpoint?.Metadata.GetMetadata<ExternalApiAttribute>() is null)
        {
            await next(context);
            return;
        }

        var started = Stopwatch.GetTimestamp();
        var failed = false;
        try
        {
            await next(context);
        }
        catch
        {
            failed = true; // the exception handler further out turns it into a 500
            throw;
        }
        finally
        {
            if (context.Features.Get<ExternalCaller>() is { } caller)
            {
                var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                recorder.TryRecord(new ApiUsageRecord(caller.ClientId, caller.CredentialId, context.Request.Method,
                    endpoint.RoutePattern.RawText ?? string.Empty, failed ? StatusCodes.Status500InternalServerError : context.Response.StatusCode,
                    (int)Math.Min(elapsed, int.MaxValue), clock.GetUtcNow()));
            }
        }
    }
}

/// <summary>Deletes usage older than the retention period (P4-3 decision 7a), in batches, like the idempotency purge.</summary>
public sealed class PurgeUsageRecords(DevGateDbContext db, IOptions<DevGateOptions> options, TimeProvider clock) : IPeriodicJob
{
    public const int MaxBatchesPerRun = 20;

    public async Task<int> RunOnceAsync(int batchSize, CancellationToken cancellationToken)
    {
        var cutoff = clock.GetUtcNow().AddDays(-options.Value.UsageRetentionDays);
        var total = 0;
        for (var batch = 0; batch < MaxBatchesPerRun; batch++)
        {
            var deleted = await db.ApiUsageRecords
                .Where(x => x.OccurredAtUtc < cutoff)
                .OrderBy(x => x.Id)
                .Take(batchSize)
                .ExecuteDeleteAsync(cancellationToken);
            total += deleted;
            if (deleted < batchSize)
                break;
        }

        return total;
    }
}
