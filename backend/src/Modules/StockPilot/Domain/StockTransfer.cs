using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.Modules.StockPilot.Domain;

/// <summary>
/// Stock moved from one warehouse to another (P2-4). Instant (decision 1a): the TransferOut at the source and the
/// TransferIn at the destination are written in one transaction, so stock is never in two places or none, and the
/// product's total doesn't change. One product per transfer (decision 5a). Like movements, a transfer is never edited:
/// a mistake is undone by transferring back.
/// </summary>
public sealed class StockTransfer
{
    private StockTransfer()
    {
    }

    public Guid Id { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid FromWarehouseId { get; private set; }
    public Guid ToWarehouseId { get; private set; }
    public decimal Quantity { get; private set; }
    public string? Reference { get; private set; }
    public string? Note { get; private set; }
    public Guid ActorId { get; private set; }
    public DateTimeOffset OccurredAtUtc { get; private set; }

    /// <summary>
    /// Checks the transfer and returns it with its two ledger changes, which share its id and moment. The source must
    /// differ from the destination, both must be active, and the quantity follows the product's unit. Whether the
    /// source has enough is decided by the database when the changes are applied (ADR-015).
    /// </summary>
    public static TransferPlan Plan(Product product, UnitOfMeasure unit, Warehouse from, Warehouse to, decimal quantity,
        string? reference, string? note, Guid actorId, TimeProvider clock)
    {
        if (from.Id == to.Id)
            throw new DomainValidationException("transfer.same_warehouse", "A transfer needs two different warehouses.");

        var id = Guid.NewGuid();
        var now = clock.GetUtcNow();
        var @out = StockChange.Create(product, unit, from, MovementType.TransferOut, quantity, null, reference, note, actorId, now, id);
        var @in = StockChange.Create(product, unit, to, MovementType.TransferIn, quantity, null, reference, note, actorId, now, id);

        var transfer = new StockTransfer
        {
            Id = id,
            ProductId = product.Id,
            FromWarehouseId = from.Id,
            ToWarehouseId = to.Id,
            Quantity = @out.Quantity,
            Reference = @out.Reference,
            Note = @out.Note,
            ActorId = actorId,
            OccurredAtUtc = now,
        };
        return new TransferPlan(transfer, @out, @in);
    }
}

/// <summary>A checked transfer and the two changes the ledger applies for it, together.</summary>
public sealed record TransferPlan(StockTransfer Transfer, StockChange Out, StockChange In);
