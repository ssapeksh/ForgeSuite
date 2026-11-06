using System.Threading.Channels;
using ForgeSuite.Modules.DevGate.Domain;

namespace ForgeSuite.Modules.DevGate.Application;

/// <summary>
/// Takes usage records off the request path (P4-3 decision 2a): <see cref="TryRecord"/> only puts the record in a
/// bounded in-memory buffer; a background writer saves them in batches. A full buffer drops the record and counts it,
/// so a slow database never slows a partner's call.
/// </summary>
public interface IUsageRecorder
{
    /// <summary>False when the buffer is full and the record was dropped (counted in <see cref="Dropped"/>).</summary>
    bool TryRecord(ApiUsageRecord record);

    /// <summary>Writes everything buffered now; returns how many records. Tests use it instead of waiting for the writer.</summary>
    Task<int> FlushAsync(CancellationToken cancellationToken);

    /// <summary>Records lost since start: buffer full, or a batch that failed twice.</summary>
    long Dropped { get; }
}

/// <summary>Settings for the usage buffer and its writer (section "DevGate:UsageWriter").</summary>
public sealed class UsageWriterOptions
{
    public const string Section = "DevGate:UsageWriter";

    /// <summary>False: nothing writes in the background (integration tests flush explicitly). Records are still buffered.</summary>
    public bool Enabled { get; set; } = true;

    public int Capacity { get; set; } = 10_000;
    public int BatchSize { get; set; } = 500;
    public TimeSpan FlushInterval { get; set; } = TimeSpan.FromSeconds(2);
}

public static class UsageBatches
{
    /// <summary>
    /// Waits for the first record, then keeps reading until the batch has <paramref name="size"/> records or
    /// <paramref name="interval"/> has passed since that first record, whichever comes first. Cancellation ends the wait
    /// and returns what was read so far (shutdown still writes it); an empty list means nothing came, or the buffer was
    /// completed.
    /// </summary>
    public static async Task<List<T>> ReadBatchAsync<T>(ChannelReader<T> reader, int size, TimeSpan interval,
        CancellationToken cancellationToken)
    {
        var batch = new List<T>(size);
        try
        {
            if (!await reader.WaitToReadAsync(cancellationToken))
                return batch;

            using var window = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            window.CancelAfter(interval);
            while (batch.Count < size)
            {
                if (reader.TryRead(out var item))
                {
                    batch.Add(item);
                    continue;
                }

                if (!await reader.WaitToReadAsync(window.Token))
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            // The interval ended (or shutdown began): hand over what we have.
        }

        return batch;
    }
}
