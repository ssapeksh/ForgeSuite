using System.Data;
using System.Data.Common;
using System.Globalization;
using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.StockPilot.Application;
using ForgeSuite.Modules.StockPilot.Domain;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;

/// <summary>
/// ADR-015: every balance change is ONE SQL statement that checks and changes the row at once, returning the new values
/// (OUTPUT) for the ledger line. There is no "read the balance, decide, write it back" gap for a parallel request to
/// slip into, so no lost updates and no overselling, without row versions or retries. The movement is inserted in the
/// same transaction, so a balance never changes without its ledger line.
/// </summary>
internal sealed class StockLedger(StockPilotDbContext db) : IStockLedger
{
    private const string Balances = "[stockpilot].[InventoryBalances]";
    private const string Reservations = "[stockpilot].[StockReservations]";

    // SQL Server: 2601 = duplicate key in a unique index, 2627 = unique constraint violation.
    private static readonly HashSet<int> UniqueViolations = [2601, 2627];

    public Task<StockMovement> RecordAsync(StockChange change, CancellationToken cancellationToken) =>
        InTransactionAsync(async transaction =>
        {
            var after = await ApplyAsync(transaction, change, cancellationToken);
            var movement = change.ToMovement(after.OnHand, after.Reserved);
            db.StockMovements.Add(movement);
            await db.SaveChangesAsync(cancellationToken);
            return movement;
        }, cancellationToken);

    public Task<(StockMovement Out, StockMovement In)> TransferAsync(TransferPlan plan, CancellationToken cancellationToken) =>
        InTransactionAsync(async transaction =>
        {
            // Lock order (ADR-015 amendment, P2-4): the two balance rows are always changed in warehouse-id order, not
            // source-then-destination. Otherwise A→B (locks A, wants B) and B→A (locks B, wants A) at the same moment
            // wait for each other and SQL Server kills one (deadlock, error 1205). If the destination comes first and
            // the source then hasn't enough, the exception rolls the increase back with everything else.
            var sourceFirst = plan.Out.WarehouseId.CompareTo(plan.In.WarehouseId) < 0;
            BalanceAfter outAfter, inAfter;
            if (sourceFirst)
            {
                outAfter = await ApplyAsync(transaction, plan.Out, cancellationToken);
                inAfter = await ApplyAsync(transaction, plan.In, cancellationToken);
            }
            else
            {
                inAfter = await ApplyAsync(transaction, plan.In, cancellationToken);
                outAfter = await ApplyAsync(transaction, plan.Out, cancellationToken);
            }

            var movements = (plan.Out.ToMovement(outAfter.OnHand, outAfter.Reserved), plan.In.ToMovement(inAfter.OnHand, inAfter.Reserved));
            db.StockTransfers.Add(plan.Transfer);
            db.StockMovements.AddRange(movements.Item1, movements.Item2);
            await db.SaveChangesAsync(cancellationToken);
            return movements;
        }, cancellationToken);

    /// <summary>
    /// Runs <paramref name="work"/> in the caller's transaction when there is one (the Idempotency-Key filter's,
    /// ADR-005), so the movements and the key commit together; otherwise in a transaction of its own.
    /// </summary>
    private async Task<T> InTransactionAsync<T>(Func<IDbContextTransaction, Task<T>> work, CancellationToken cancellationToken)
    {
        await using var owned = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        var result = await work(owned ?? db.Database.CurrentTransaction!);
        if (owned is not null)
            await owned.CommitAsync(cancellationToken);
        return result;
    }

    public Task<StockMovement> ReserveAsync(ReservationPlan plan, CancellationToken cancellationToken) =>
        InTransactionAsync(async transaction =>
        {
            var after = await ApplyAsync(transaction, plan.Change, cancellationToken);
            var movement = plan.Change.ToMovement(after.OnHand, after.Reserved);
            db.StockReservations.Add(plan.Reservation);
            db.StockMovements.Add(movement);
            await db.SaveChangesAsync(cancellationToken);
            return movement;
        }, cancellationToken);

    public async Task<ReserveAllOutcome> ReserveAllAsync(IReadOnlyList<ReservationPlan> plans, CancellationToken cancellationToken)
    {
        try
        {
            await InTransactionAsync(async transaction =>
            {
                // Lock order (ADR-008, extending the ADR-015 amendment for transfers): balance rows are taken in (warehouse,
                // product) order. A transfer's two rows (one product, ordered by warehouse) follow the same order, so two
                // multi-line reservations, or one and a transfer, can't each hold a row the other is waiting for.
                var ordered = plans.Select((plan, index) => (Plan: plan, Index: index))
                    .OrderBy(x => x.Plan.Change.WarehouseId).ThenBy(x => x.Plan.Change.ProductId);
                foreach (var (plan, index) in ordered)
                {
                    var after = await DecreaseAvailableAsync(transaction, plan.Change, cancellationToken)
                        ?? throw new LineShortException(index, await AvailableAsync(transaction, plan.Change, cancellationToken));
                    db.StockReservations.Add(plan.Reservation);
                    db.StockMovements.Add(plan.Change.ToMovement(after.OnHand, after.Reserved));
                }

                await db.SaveChangesAsync(cancellationToken);
                return true;
            }, cancellationToken);
            return ReserveAllOutcome.Done;
        }
        catch (LineShortException e)
        {
            // The transaction was rolled back: every balance change above is undone. Forget the unsaved rows too.
            db.ChangeTracker.Clear();
            return new ReserveAllOutcome(ReserveAllStatus.Short, e.PlanIndex, e.Available);
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException sql && UniqueViolations.Contains(sql.Number))
        {
            // UX_StockReservations_ActiveSource: someone else holds one of these source lines already (a racing or
            // repeated reserve). Rolled back; the caller reads the holds that won.
            db.ChangeTracker.Clear();
            return new ReserveAllOutcome(ReserveAllStatus.AlreadyHeld);
        }
    }

    public async Task<IReadOnlyList<SourceHold>> ActiveHoldsForSourceAsync(string sourceType, Guid sourceId, CancellationToken cancellationToken) =>
        await db.StockReservations.AsNoTracking()
            .Where(r => r.Status == ReservationStatus.Active && r.SourceType == sourceType && r.SourceId == sourceId)
            .OrderBy(r => r.SourceLine)
            .Select(r => new SourceHold(r.SourceLine!.Value, r.Id, r.ProductId, r.WarehouseId, r.Quantity))
            .ToListAsync(cancellationToken);

    public async Task<decimal> AvailableAsync(Guid productId, Guid warehouseId, CancellationToken cancellationToken) =>
        await db.InventoryBalances.AsNoTracking()
            .Where(b => b.ProductId == productId && b.WarehouseId == warehouseId)
            .Select(b => b.QuantityOnHand - b.QuantityReserved)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<StockMovement> CloseReservationAsync(Guid reservationId, ReservationStatus outcome, Guid actorId, DateTimeOffset now,
        CancellationToken cancellationToken) =>
        InTransactionAsync(async transaction =>
        {
            // Lock order: the reservation row first, then its balance. Every path that closes a reservation does the same,
            // and each touches one balance, so they can't deadlock with each other or with transfers.
            var closed = await CloseAsync(transaction, reservationId, outcome, actorId, now, cancellationToken)
                ?? throw await WhyNotClosedAsync(transaction, reservationId, outcome, cancellationToken);

            var change = StockChange.Closing(closed.ProductId, closed.WarehouseId, closed.Quantity, outcome.ClosingMovement(), reservationId,
                closed.Reference, actorId, now);
            var after = await ApplyAsync(transaction, change, cancellationToken);
            var movement = change.ToMovement(after.OnHand, after.Reserved);
            db.StockMovements.Add(movement);
            await db.SaveChangesAsync(cancellationToken);
            return movement;
        }, cancellationToken);

    /// <summary>
    /// One guarded statement for one change:
    /// <list type="bullet">
    /// <item>stock in (receipt, adjustment in, transfer in): add, creating the row on first use;</item>
    /// <item>out of AVAILABLE stock (issue, adjustment out, transfer out, reserve): only while available ≥ quantity,
    /// else 409 stock.insufficient;</item>
    /// <item>out of RESERVED stock (release, consume, expire): the reservation's own hold, there by construction.</item>
    /// </list>
    /// </summary>
    private async Task<BalanceAfter> ApplyAsync(IDbContextTransaction transaction, StockChange change, CancellationToken cancellationToken) =>
        (change.OnHandDelta, change.ReservedDelta) switch
        {
            ( > 0, 0) => await IncreaseAsync(transaction, change, cancellationToken),
            ( < 0, 0) or (0, > 0) => await DecreaseAvailableAsync(transaction, change, cancellationToken)
                ?? throw await InsufficientAsync(transaction, change, cancellationToken),
            ( <= 0, < 0) => await UpdateAsync(transaction, change, "AND QuantityReserved >= @quantity", cancellationToken)
                ?? throw new InvalidOperationException($"Reservation {change.ReservationId}: less is reserved than it holds."),
            _ => throw new NotSupportedException($"{change.Type} isn't a balance change the ledger knows."),
        };

    /// <summary>
    /// Flips an Active reservation to <paramref name="outcome"/> and returns what it held; null when it isn't Active (or,
    /// for consume, is past its expiry; for expire, isn't due yet). Only one of several racing closes can win.
    /// </summary>
    private async Task<ClosedReservation?> CloseAsync(IDbContextTransaction transaction, Guid reservationId, ReservationStatus outcome,
        Guid actorId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var timeGuard = outcome switch
        {
            ReservationStatus.Consumed => "AND (ExpiresAtUtc IS NULL OR ExpiresAtUtc > @now)",
            ReservationStatus.Expired => "AND ExpiresAtUtc <= @now",
            _ => "",
        };
        await using var command = Command(transaction, $"""
            UPDATE {Reservations}
            SET Status = @outcome, ClosedAtUtc = @now, ClosedById = @actorId
            OUTPUT inserted.ProductId, inserted.WarehouseId, inserted.Quantity, inserted.Reference
            WHERE Id = @id AND Status = N'Active' {timeGuard};
            """, ("@id", reservationId), ("@outcome", outcome.ToString()), ("@now", now), ("@actorId", actorId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new ClosedReservation(reader.GetGuid(0), reader.GetGuid(1), reader.GetDecimal(2), reader.IsDBNull(3) ? null : reader.GetString(3))
            : null;
    }

    private async Task<DomainException> WhyNotClosedAsync(IDbContextTransaction transaction, Guid reservationId, ReservationStatus outcome,
        CancellationToken cancellationToken)
    {
        await using var command = Command(transaction, $"SELECT Status, ExpiresAtUtc FROM {Reservations} WHERE Id = @id;", ("@id", reservationId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return new DomainNotFoundException("reservation.not_found", $"Reservation {reservationId} doesn't exist.");

        var status = reader.GetString(0);
        if (status != nameof(ReservationStatus.Active))
            return new DomainRuleViolationException("reservation.not_active", $"This reservation has already ended ({status}).");

        // Still Active, so the time guard said no: consuming too late, or expiring too early (or never: no expiry set).
        DateTimeOffset? expires = reader.IsDBNull(1) ? null : reader.GetFieldValue<DateTimeOffset>(1);
        return outcome == ReservationStatus.Consumed
            ? new DomainRuleViolationException("reservation.expired",
                $"This reservation expired at {expires:u}, so it can't be consumed. Release it, or reserve again.")
            : new DomainRuleViolationException("reservation.not_due",
                expires is null ? "This reservation has no expiry." : $"This reservation doesn't expire until {expires:u}.");
    }

    private DbCommand Command(IDbContextTransaction transaction, string sql, params (string Name, object Value)[] parameters)
    {
        var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            Add(command, name, value);
        return command;
    }

    public async Task<IReadOnlyList<DueReservation>> DueForExpiryAsync(DateTimeOffset now, int batchSize, CancellationToken cancellationToken) =>
        await db.StockReservations.AsNoTracking()
            .Where(r => r.Status == ReservationStatus.Active && r.ExpiresAtUtc <= now) // the filtered index on ExpiresAtUtc
            .OrderBy(r => r.ExpiresAtUtc)
            .Take(batchSize)
            .Select(r => new DueReservation(r.Id, r.ActorId))
            .ToListAsync(cancellationToken);

    public Task<bool> HoldsStockAsync(Guid warehouseId, CancellationToken cancellationToken) =>
        db.InventoryBalances.AnyAsync(x => x.WarehouseId == warehouseId && x.QuantityOnHand > 0, cancellationToken);

    /// <summary>Adds stock, creating the balance row on first use.</summary>
    private async Task<BalanceAfter> IncreaseAsync(IDbContextTransaction transaction, StockChange change, CancellationToken cancellationToken)
    {
        if (await UpdateAsync(transaction, change, guard: null, cancellationToken) is { } updated)
            return updated;

        try
        {
            return (await RunAsync(transaction, $"""
                INSERT INTO {Balances} (Id, ProductId, WarehouseId, QuantityOnHand, QuantityReserved, UpdatedAtUtc)
                OUTPUT inserted.QuantityOnHand, inserted.QuantityReserved
                VALUES (@id, @productId, @warehouseId, @quantity, 0, @now);
                """, change, cancellationToken, ("@id", Guid.NewGuid())))!.Value;
        }
        catch (SqlException e) when (UniqueViolations.Contains(e.Number))
        {
            // Another request created the row between our UPDATE and INSERT (its first receipt raced ours). The failed
            // INSERT only ends that statement, not our transaction, and the row now exists: add to it.
            return (await UpdateAsync(transaction, change, guard: null, cancellationToken))!.Value;
        }
    }

    /// <summary>
    /// Takes stock out of what's available (on hand minus reserved): by issuing it, or by reserving it. Null when there
    /// isn't enough.
    /// </summary>
    private Task<BalanceAfter?> DecreaseAvailableAsync(IDbContextTransaction transaction, StockChange change, CancellationToken cancellationToken) =>
        UpdateAsync(transaction, change, guard: "AND QuantityOnHand - QuantityReserved >= @quantity", cancellationToken);

    private Task<BalanceAfter?> UpdateAsync(IDbContextTransaction transaction, StockChange change, string? guard, CancellationToken cancellationToken) =>
        RunAsync(transaction, $"""
            UPDATE {Balances}
            SET QuantityOnHand = QuantityOnHand + @delta, QuantityReserved = QuantityReserved + @reservedDelta, UpdatedAtUtc = @now
            OUTPUT inserted.QuantityOnHand, inserted.QuantityReserved
            WHERE ProductId = @productId AND WarehouseId = @warehouseId {guard};
            """, change, cancellationToken);

    private async Task<DomainRuleViolationException> InsufficientAsync(
        IDbContextTransaction transaction, StockChange change, CancellationToken cancellationToken)
    {
        var available = await AvailableAsync(transaction, change, cancellationToken);

        static string Format(decimal q) => q.ToString("0.###", CultureInfo.InvariantCulture);
        return new DomainRuleViolationException("stock.insufficient",
            $"Not enough stock: {Format(available)} available, {Format(change.Quantity)} requested.");
    }

    /// <summary>On hand minus reserved, read inside the transaction (0 when there's no balance row yet).</summary>
    private async Task<decimal> AvailableAsync(IDbContextTransaction transaction, StockChange change, CancellationToken cancellationToken)
    {
        await using var command = Command(transaction,
            $"SELECT QuantityOnHand - QuantityReserved FROM {Balances} WHERE ProductId = @productId AND WarehouseId = @warehouseId;",
            ("@productId", change.ProductId), ("@warehouseId", change.WarehouseId));
        return await command.ExecuteScalarAsync(cancellationToken) is decimal value ? value : 0m;
    }

    /// <summary>A line of <see cref="ReserveAllAsync"/> that wasn't available: rolls the whole transaction back.</summary>
    private sealed class LineShortException(int planIndex, decimal available) : Exception
    {
        public int PlanIndex { get; } = planIndex;
        public decimal Available { get; } = available;
    }

    /// <summary>Runs one statement with an OUTPUT clause and reads the single row it returns (null when it touched none).</summary>
    private async Task<BalanceAfter?> RunAsync(IDbContextTransaction transaction, string sql, StockChange change,
        CancellationToken cancellationToken, params (string Name, object Value)[] extra)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = sql;
        Add(command, "@productId", change.ProductId);
        Add(command, "@warehouseId", change.WarehouseId);
        AddQuantity(command, "@quantity", change.Quantity);
        AddQuantity(command, "@delta", change.OnHandDelta);
        AddQuantity(command, "@reservedDelta", change.ReservedDelta);
        Add(command, "@now", change.OccurredAtUtc);
        foreach (var (name, value) in extra)
            Add(command, name, value);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new BalanceAfter(reader.GetDecimal(0), reader.GetDecimal(1))
            : null;
    }

    private static void Add(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private static void AddQuantity(DbCommand command, string name, decimal value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = DbType.Decimal;
        parameter.Precision = Product.QuantityPrecision;
        parameter.Scale = Product.QuantityScale;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private readonly record struct BalanceAfter(decimal OnHand, decimal Reserved);

    private sealed record ClosedReservation(Guid ProductId, Guid WarehouseId, decimal Quantity, string? Reference);
}
