using ForgeSuite.BuildingBlocks.BackgroundJobs;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.BuildingBlocks.Idempotency;

/// <summary>
/// Deletes idempotency keys past their 24-hour retention (ADR-005), in batches so each DELETE is a short transaction
/// that never blocks requests for long. Until it runs, an expired key is simply treated as new by the next request.
/// </summary>
public sealed class PurgeIdempotencyRecords<TContext>(TContext db, TimeProvider clock) : IPeriodicJob
    where TContext : DbContext
{
    /// <summary>The most batches one run deletes, so a huge backlog is worked off over several runs.</summary>
    public const int MaxBatchesPerRun = 20;

    public async Task<int> RunOnceAsync(int batchSize, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var total = 0;
        for (var batch = 0; batch < MaxBatchesPerRun; batch++)
        {
            var deleted = await db.Set<IdempotencyRecord>()
                .Where(x => x.ExpiresAtUtc <= now)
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
