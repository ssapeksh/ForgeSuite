namespace ForgeSuite.Contracts.Inventory;

/// <summary>
/// Holding stock for another module's record (ADR-008): FlowForge reserves a stock request's lines when it's finally
/// approved, and releases them when it's rejected. Both calls are idempotent per source. Answers are results, not
/// exceptions: a module's exceptions aren't part of the contract.
/// </summary>
public interface IStockReservations
{
    /// <summary>
    /// Holds every line for <paramref name="source"/>, or none, in one StockPilot transaction. Lines the source already
    /// holds (an earlier attempt that crashed before its caller saved) are reused, never held twice. When any line can't
    /// be held, nothing new is held and <see cref="ReserveStockResult.Shortages"/> says why, line by line.
    /// </summary>
    Task<ReserveStockResult> ReserveForSourceAsync(StockSource source, IReadOnlyList<StockLineRequest> lines, Guid actorId,
        CancellationToken cancellationToken = default);

    /// <summary>Releases every active hold of <paramref name="source"/>; how many were released (0 when it held nothing).</summary>
    Task<int> ReleaseForSourceAsync(StockSource source, Guid actorId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Whose stock this is: <paramref name="Type"/> names the kind of record (e.g. "flowforge.request"), <paramref name="Id"/>
/// the record, and <paramref name="Reference"/> is what people see on the reservation (at most 64 characters).
/// </summary>
public sealed record StockSource(string Type, Guid Id, string Reference);

public sealed record StockLineRequest(int LineNumber, Guid ProductId, Guid WarehouseId, decimal Quantity);

public sealed record ReserveStockResult(IReadOnlyList<ReservedLine> Reserved, IReadOnlyList<StockShortage> Shortages)
{
    public bool Succeeded => Shortages.Count == 0;
}

public sealed record ReservedLine(int LineNumber, Guid ReservationId);

/// <summary>
/// A line that couldn't be held: <see cref="ShortageReason.Short"/> when less is available than requested,
/// <see cref="ShortageReason.Unavailable"/> when the product or warehouse can't take reservations (missing, closed).
/// </summary>
public sealed record StockShortage(
    int LineNumber, Guid ProductId, string? Sku, Guid WarehouseId, string? WarehouseCode, decimal Requested, decimal Available,
    ShortageReason Reason);

public enum ShortageReason
{
    Short,
    Unavailable,
}
