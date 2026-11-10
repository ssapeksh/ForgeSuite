using ForgeSuite.BuildingBlocks.BackgroundJobs;
using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.StockPilot.Domain;

namespace ForgeSuite.Modules.StockPilot.Application;

/// <summary>Persistence port for the stock ledger (ADR-015). Implemented with guarded SQL updates in Infrastructure.</summary>
public interface IStockLedger
{
    /// <summary>
    /// Applies <paramref name="change"/> to the balance and appends the movement, in one transaction. A decrease is a
    /// single guarded UPDATE that only succeeds while enough stock is available, so parallel issues can't oversell.
    /// Throws 409 stock.insufficient when there isn't enough.
    /// </summary>
    Task<StockMovement> RecordAsync(StockChange change, CancellationToken cancellationToken);

    /// <summary>
    /// Applies both halves of a transfer and stores it with its two movements, in one transaction: all or nothing.
    /// The two balance rows are always changed in the same order, so opposite transfers can't deadlock. Throws 409
    /// stock.insufficient when the source hasn't enough available.
    /// </summary>
    Task<(StockMovement Out, StockMovement In)> TransferAsync(TransferPlan plan, CancellationToken cancellationToken);

    /// <summary>
    /// Holds the stock (quantity reserved goes up, only while enough is available) and stores the reservation with its
    /// Reserve movement, in one transaction. Throws 409 stock.insufficient when there isn't enough.
    /// </summary>
    Task<StockMovement> ReserveAsync(ReservationPlan plan, CancellationToken cancellationToken);

    /// <summary>
    /// Holds every plan's stock and stores the reservations with their Reserve movements in ONE transaction, all or
    /// nothing (ADR-008). Balance rows are locked in (warehouse, product) order. Short: the plan that wasn't available
    /// and how much was; AlreadyHeld: one of the source lines already has an active hold (a racing or repeated call).
    /// </summary>
    Task<ReserveAllOutcome> ReserveAllAsync(IReadOnlyList<ReservationPlan> plans, CancellationToken cancellationToken);

    /// <summary>The active holds of one source (another module's record), by source line.</summary>
    Task<IReadOnlyList<SourceHold>> ActiveHoldsForSourceAsync(string sourceType, Guid sourceId, CancellationToken cancellationToken);

    /// <summary>On hand minus reserved now (0 when nothing was ever stocked there). A read, not a promise.</summary>
    Task<decimal> AvailableAsync(Guid productId, Guid warehouseId, CancellationToken cancellationToken);

    /// <summary>
    /// Ends an Active reservation as <paramref name="outcome"/> with one guarded update, then gives the hold back
    /// (Released, Expired) or takes the stock out (Consumed), with its movement, in one transaction. 404
    /// reservation.not_found; 409 reservation.not_active when it already ended (it lost a race, or it's a repeat);
    /// 409 reservation.expired when consuming after its expiry time; 409 reservation.not_due when expiring too early.
    /// </summary>
    Task<StockMovement> CloseReservationAsync(Guid reservationId, ReservationStatus outcome, Guid actorId, DateTimeOffset now,
        CancellationToken cancellationToken);

    /// <summary>At most <paramref name="batchSize"/> Active reservations whose expiry is at or before now, oldest first.</summary>
    Task<IReadOnlyList<DueReservation>> DueForExpiryAsync(DateTimeOffset now, int batchSize, CancellationToken cancellationToken);

    /// <summary>True when any product has quantity on hand in the warehouse.</summary>
    Task<bool> HoldsStockAsync(Guid warehouseId, CancellationToken cancellationToken);
}

public sealed record StockCommand(Guid ProductId, Guid WarehouseId, decimal Quantity, string? Reference, string? Note);

public enum ReserveAllStatus
{
    Done,
    Short,
    AlreadyHeld,
}

/// <summary>How <see cref="IStockLedger.ReserveAllAsync"/> went; for Short, which plan (by index) and what was available.</summary>
public sealed record ReserveAllOutcome(ReserveAllStatus Status, int? ShortPlanIndex = null, decimal Available = 0)
{
    public static readonly ReserveAllOutcome Done = new(ReserveAllStatus.Done);
}

/// <summary>An active reservation held for one line of a source.</summary>
public sealed record SourceHold(int SourceLine, Guid ReservationId, Guid ProductId, Guid WarehouseId, decimal Quantity);

/// <summary>A reservation the expiry job should end, and who made it (recorded as the one who closed it).</summary>
public sealed record DueReservation(Guid Id, Guid ActorId);

public sealed record ReserveCommand(Guid ProductId, Guid WarehouseId, decimal Quantity, string? Reference, string? Note, DateTimeOffset? ExpiresAtUtc);

public sealed record TransferCommand(Guid ProductId, Guid FromWarehouseId, Guid ToWarehouseId, decimal Quantity, string? Reference, string? Note);

public enum AdjustmentDirection
{
    In,
    Out,
}

/// <summary>Receipts, issues and adjustments (P2-2). Each one is a single movement in the ledger.</summary>
public sealed class RecordStockMovement(ICatalogStore catalog, IStockLedger ledger, ICurrentUser currentUser, TimeProvider clock)
{
    public Task<StockMovement> ReceiveAsync(StockCommand command, CancellationToken cancellationToken) =>
        RecordAsync(command, MovementType.Receipt, reasonId: null, cancellationToken);

    public Task<StockMovement> IssueAsync(StockCommand command, CancellationToken cancellationToken) =>
        RecordAsync(command, MovementType.Issue, reasonId: null, cancellationToken);

    public Task<StockMovement> AdjustAsync(StockCommand command, AdjustmentDirection direction, int reasonId, CancellationToken cancellationToken) =>
        RecordAsync(command, direction == AdjustmentDirection.In ? MovementType.AdjustmentIn : MovementType.AdjustmentOut, reasonId, cancellationToken);

    private async Task<StockMovement> RecordAsync(StockCommand command, MovementType type, int? reasonId, CancellationToken cancellationToken)
    {
        var product = await catalog.FindProductAsync(command.ProductId, cancellationToken)
            ?? throw new DomainNotFoundException("product.not_found", $"Product {command.ProductId} doesn't exist.");
        var warehouse = await catalog.FindWarehouseAsync(command.WarehouseId, cancellationToken)
            ?? throw new DomainNotFoundException("warehouse.not_found", $"Warehouse {command.WarehouseId} doesn't exist.");
        var unit = (await catalog.FindUnitAsync(product.UnitOfMeasureId, cancellationToken))!;
        AdjustmentReason? reason = null;
        if (reasonId is { } id)
            reason = await catalog.FindAdjustmentReasonAsync(id, cancellationToken)
                ?? throw new DomainValidationException("stock.reason_unknown", $"Adjustment reason {id} doesn't exist.");

        var change = StockChange.Create(product, unit, warehouse, type, command.Quantity, reason, command.Reference, command.Note,
            await currentUser.GetUserIdAsync(cancellationToken), clock);
        return await ledger.RecordAsync(change, cancellationToken);
    }
}

/// <summary>Moves stock between two warehouses (P2-4): one transfer, two movements, one transaction.</summary>
public sealed class TransferStock(ICatalogStore catalog, IStockLedger ledger, ICurrentUser currentUser, TimeProvider clock)
{
    public async Task<StockTransfer> TransferAsync(TransferCommand command, CancellationToken cancellationToken)
    {
        var product = await catalog.FindProductAsync(command.ProductId, cancellationToken)
            ?? throw new DomainNotFoundException("product.not_found", $"Product {command.ProductId} doesn't exist.");
        var from = await FindWarehouseAsync(command.FromWarehouseId, cancellationToken);
        var to = await FindWarehouseAsync(command.ToWarehouseId, cancellationToken);
        var unit = (await catalog.FindUnitAsync(product.UnitOfMeasureId, cancellationToken))!;

        var plan = StockTransfer.Plan(product, unit, from, to, command.Quantity, command.Reference, command.Note,
            await currentUser.GetUserIdAsync(cancellationToken), clock);
        await ledger.TransferAsync(plan, cancellationToken);
        return plan.Transfer;
    }

    private async Task<Warehouse> FindWarehouseAsync(Guid id, CancellationToken cancellationToken) =>
        await catalog.FindWarehouseAsync(id, cancellationToken)
        ?? throw new DomainNotFoundException("warehouse.not_found", $"Warehouse {id} doesn't exist.");
}

/// <summary>Reservations (P2-5): hold stock, then give it back or take it out.</summary>
public sealed class ManageReservations(ICatalogStore catalog, IStockLedger ledger, ICurrentUser currentUser, TimeProvider clock)
{
    public async Task<StockReservation> ReserveAsync(ReserveCommand command, CancellationToken cancellationToken)
    {
        var product = await catalog.FindProductAsync(command.ProductId, cancellationToken)
            ?? throw new DomainNotFoundException("product.not_found", $"Product {command.ProductId} doesn't exist.");
        var warehouse = await catalog.FindWarehouseAsync(command.WarehouseId, cancellationToken)
            ?? throw new DomainNotFoundException("warehouse.not_found", $"Warehouse {command.WarehouseId} doesn't exist.");
        var unit = (await catalog.FindUnitAsync(product.UnitOfMeasureId, cancellationToken))!;

        var plan = StockReservation.Plan(product, unit, warehouse, command.Quantity, command.Reference, command.Note,
            command.ExpiresAtUtc, await currentUser.GetUserIdAsync(cancellationToken), clock);
        await ledger.ReserveAsync(plan, cancellationToken);
        return plan.Reservation;
    }

    /// <summary>Gives the held stock back to available. Allowed even past the expiry time (decision 4a).</summary>
    public async Task ReleaseAsync(Guid reservationId, CancellationToken cancellationToken) =>
        await ledger.CloseReservationAsync(reservationId, ReservationStatus.Released, await currentUser.GetUserIdAsync(cancellationToken),
            clock.GetUtcNow(), cancellationToken);

    /// <summary>Takes the whole reservation out of stock (decision 2a). Refused once it's past its expiry time.</summary>
    public async Task ConsumeAsync(Guid reservationId, CancellationToken cancellationToken) =>
        await ledger.CloseReservationAsync(reservationId, ReservationStatus.Consumed, await currentUser.GetUserIdAsync(cancellationToken),
            clock.GetUtcNow(), cancellationToken);
}

/// <summary>
/// The reservation expiry job (P2-5b, ADR-016): ends every Active reservation past its expiry and gives its stock back,
/// one small transaction each. It uses the same guarded close as release and consume, so when a person or another API
/// instance gets there first, the job just skips that one: each reservation still ends exactly once.
/// </summary>
public sealed class ExpireReservations(IStockLedger ledger, TimeProvider clock) : IPeriodicJob
{
    /// <summary>The most batches one run works through; anything left waits for the next run.</summary>
    public const int MaxBatchesPerRun = 10;

    public async Task<int> RunOnceAsync(int batchSize, CancellationToken cancellationToken) =>
        (await RunAsync(batchSize, cancellationToken)).Expired;

    /// <summary>Expired: ended by this run. Skipped: someone else ended it between the read and the close.</summary>
    public async Task<(int Expired, int Skipped)> RunAsync(int batchSize, CancellationToken cancellationToken)
    {
        var (expired, skipped) = (0, 0);
        for (var batch = 0; batch < MaxBatchesPerRun; batch++)
        {
            var now = clock.GetUtcNow();
            var due = await ledger.DueForExpiryAsync(now, batchSize, cancellationToken);
            foreach (var reservation in due)
            {
                try
                {
                    await ledger.CloseReservationAsync(reservation.Id, ReservationStatus.Expired, reservation.ActorId, now, cancellationToken);
                    expired++;
                }
                catch (DomainRuleViolationException e) when (e.Code == "reservation.not_active")
                {
                    skipped++; // released, consumed or expired by someone else first
                }
            }

            if (due.Count < batchSize)
                break;
        }

        return (expired, skipped);
    }
}
