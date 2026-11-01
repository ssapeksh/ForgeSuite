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

    // SQL Server: 2601 = duplicate key in a unique index, 2627 = unique constraint violation.
    private static readonly HashSet<int> UniqueViolations = [2601, 2627];

    public async Task<StockMovement> RecordAsync(StockChange change, CancellationToken cancellationToken)
    {
        // Join the caller's transaction when there is one (the Idempotency-Key filter's, ADR-005), so the movement and
        // the key commit together. Otherwise this is the whole unit of work.
        await using var owned = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        var transaction = owned ?? db.Database.CurrentTransaction!;

        var after = change.OnHandDelta switch
        {
            > 0 => await IncreaseAsync(transaction, change, cancellationToken),
            < 0 => await DecreaseAsync(transaction, change, cancellationToken)
                ?? throw await InsufficientAsync(transaction, change, cancellationToken),
            _ => throw new NotSupportedException($"{change.Type} doesn't change quantity on hand; it arrives with reservations (P2-5)."),
        };

        var movement = change.ToMovement(after.OnHand, after.Reserved);
        db.StockMovements.Add(movement);
        await db.SaveChangesAsync(cancellationToken);
        if (owned is not null)
            await owned.CommitAsync(cancellationToken);
        return movement;
    }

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

    /// <summary>Removes stock only if that much is available (on hand minus reserved). Null when there isn't enough.</summary>
    private Task<BalanceAfter?> DecreaseAsync(IDbContextTransaction transaction, StockChange change, CancellationToken cancellationToken) =>
        UpdateAsync(transaction, change, guard: "AND QuantityOnHand - QuantityReserved >= @quantity", cancellationToken);

    private Task<BalanceAfter?> UpdateAsync(IDbContextTransaction transaction, StockChange change, string? guard, CancellationToken cancellationToken) =>
        RunAsync(transaction, $"""
            UPDATE {Balances}
            SET QuantityOnHand = QuantityOnHand + @delta, UpdatedAtUtc = @now
            OUTPUT inserted.QuantityOnHand, inserted.QuantityReserved
            WHERE ProductId = @productId AND WarehouseId = @warehouseId {guard};
            """, change, cancellationToken);

    private async Task<DomainRuleViolationException> InsufficientAsync(
        IDbContextTransaction transaction, StockChange change, CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = $"SELECT QuantityOnHand - QuantityReserved FROM {Balances} WHERE ProductId = @productId AND WarehouseId = @warehouseId;";
        Add(command, "@productId", change.ProductId);
        Add(command, "@warehouseId", change.WarehouseId);
        var available = await command.ExecuteScalarAsync(cancellationToken) is decimal value ? value : 0m;

        static string Format(decimal q) => q.ToString("0.###", CultureInfo.InvariantCulture);
        return new DomainRuleViolationException("stock.insufficient",
            $"Not enough stock: {Format(available)} available, {Format(change.Quantity)} requested.");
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
}
