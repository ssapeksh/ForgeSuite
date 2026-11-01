using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.Modules.StockPilot.Domain;

/// <summary>
/// Every kind of balance change (DB design). The quantity on a movement is always positive; the type says which way
/// it moved. P2-2 records Receipt, Issue, AdjustmentIn and AdjustmentOut; transfers (P2-4) and reservations (P2-5)
/// use the rest.
/// </summary>
public enum MovementType
{
    Receipt,
    Issue,
    AdjustmentIn,
    AdjustmentOut,
    TransferOut,
    TransferIn,
    Reserve,
    Release,
    Consume,
    Expire,
}

public static class MovementTypes
{
    /// <summary>+1 when the movement adds to quantity on hand, -1 when it removes, 0 when it doesn't change it.</summary>
    public static int OnHandDirection(this MovementType type) => type switch
    {
        MovementType.Receipt or MovementType.AdjustmentIn or MovementType.TransferIn => 1,
        MovementType.Issue or MovementType.AdjustmentOut or MovementType.TransferOut or MovementType.Consume => -1,
        MovementType.Reserve or MovementType.Release or MovementType.Expire => 0,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    /// <summary>+1 when the movement adds to quantity reserved, -1 when it removes, 0 when it doesn't change it (P2-5).</summary>
    public static int ReservedDirection(this MovementType type) => type switch
    {
        MovementType.Reserve => 1,
        MovementType.Release or MovementType.Consume or MovementType.Expire => -1,
        _ => 0,
    };

    /// <summary>The four movements that belong to a reservation: Reserve, Release, Consume, Expire.</summary>
    public static bool IsReservation(this MovementType type) =>
        type is MovementType.Reserve or MovementType.Release or MovementType.Consume or MovementType.Expire;
}

/// <summary>
/// Quantity on hand and reserved for one product in one warehouse. Changed only by single guarded SQL statements
/// (ADR-015), never by loading, editing and saving the entity, so two changes can't overwrite each other.
/// </summary>
public sealed class InventoryBalance
{
    private InventoryBalance()
    {
    }

    public Guid Id { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public decimal QuantityOnHand { get; private set; }
    public decimal QuantityReserved { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    /// <summary>What can still be issued or reserved.</summary>
    public decimal QuantityAvailable => QuantityOnHand - QuantityReserved;
}

/// <summary>
/// One line of the stock ledger. Append-only: nothing in ForgeSuite updates or deletes a movement; a mistake is
/// corrected by a new movement (an adjustment). OnHandAfter/ReservedAfter snapshot the balance right after it.
/// </summary>
public sealed class StockMovement
{
    public const int ReferenceMaxLength = 64;
    public const int NoteMaxLength = 500;

    private StockMovement()
    {
    }

    internal StockMovement(StockChange change, decimal onHandAfter, decimal reservedAfter)
    {
        ProductId = change.ProductId;
        WarehouseId = change.WarehouseId;
        Type = change.Type;
        Quantity = change.Quantity;
        AdjustmentReasonId = change.AdjustmentReasonId;
        TransferId = change.TransferId;
        ReservationId = change.ReservationId;
        Reference = change.Reference;
        Note = change.Note;
        ActorId = change.ActorId;
        OccurredAtUtc = change.OccurredAtUtc;
        OnHandAfter = onHandAfter;
        ReservedAfter = reservedAfter;
    }

    public long Id { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public MovementType Type { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal OnHandAfter { get; private set; }
    public decimal ReservedAfter { get; private set; }
    public int? AdjustmentReasonId { get; private set; }

    /// <summary>The transfer this line is one half of (TransferOut/TransferIn only, P2-4).</summary>
    public Guid? TransferId { get; private set; }

    /// <summary>The reservation this line belongs to (Reserve/Release/Consume/Expire only, P2-5).</summary>
    public Guid? ReservationId { get; private set; }

    public string? Reference { get; private set; }
    public string? Note { get; private set; }
    public Guid ActorId { get; private set; }
    public DateTimeOffset OccurredAtUtc { get; private set; }
}

/// <summary>
/// A validated request to change stock: everything a movement needs except the balance after, which only the database
/// knows at the moment it applies the change. Construct it through <see cref="Create"/>.
/// </summary>
public sealed record StockChange
{
    private StockChange(Guid productId, Guid warehouseId, MovementType type, decimal quantity, int? adjustmentReasonId,
        Guid? transferId, Guid? reservationId, string? reference, string? note, Guid actorId, DateTimeOffset occurredAtUtc)
    {
        ProductId = productId;
        WarehouseId = warehouseId;
        Type = type;
        Quantity = quantity;
        AdjustmentReasonId = adjustmentReasonId;
        TransferId = transferId;
        ReservationId = reservationId;
        Reference = reference;
        Note = note;
        ActorId = actorId;
        OccurredAtUtc = occurredAtUtc;
    }

    public Guid ProductId { get; }
    public Guid WarehouseId { get; }
    public MovementType Type { get; }
    public decimal Quantity { get; }
    public int? AdjustmentReasonId { get; }
    public Guid? TransferId { get; }
    public Guid? ReservationId { get; }
    public string? Reference { get; }
    public string? Note { get; }
    public Guid ActorId { get; }
    public DateTimeOffset OccurredAtUtc { get; }

    /// <summary>Signed effect on quantity on hand.</summary>
    public decimal OnHandDelta => Type.OnHandDirection() * Quantity;

    /// <summary>Signed effect on quantity reserved.</summary>
    public decimal ReservedDelta => Type.ReservedDirection() * Quantity;

    /// <summary>
    /// The rules every movement shares: positive quantity with at most 3 decimals, whole numbers for whole-number
    /// units; an active warehouse; an active product for anything that ADDS stock (discontinued stock can still leave,
    /// and can be moved between warehouses: a TransferIn relocates stock, nothing new arrives, P2-4 decision 2a);
    /// a reason for adjustments; short reference and note.
    /// </summary>
    public static StockChange Create(Product product, UnitOfMeasure unit, Warehouse warehouse, MovementType type, decimal quantity,
        AdjustmentReason? reason, string? reference, string? note, Guid actorId, TimeProvider clock) =>
        Create(product, unit, warehouse, type, quantity, reason, reference, note, actorId, clock.GetUtcNow());

    /// <summary>
    /// The same rules, at a given moment and for a given transfer or reservation, so the parts of one event share them.
    /// </summary>
    internal static StockChange Create(Product product, UnitOfMeasure unit, Warehouse warehouse, MovementType type, decimal quantity,
        AdjustmentReason? reason, string? reference, string? note, Guid actorId, DateTimeOffset occurredAtUtc,
        Guid? transferId = null, Guid? reservationId = null)
    {
        var isTransfer = type is MovementType.TransferOut or MovementType.TransferIn;
        if (isTransfer != transferId.HasValue)
            throw new ArgumentException("Transfer movements, and only they, belong to a transfer.", nameof(transferId));
        if (type.IsReservation() != reservationId.HasValue)
            throw new ArgumentException("Reservation movements, and only they, belong to a reservation.", nameof(reservationId));
        if (unit.Id != product.UnitOfMeasureId)
            throw new ArgumentException("Pass the product's own unit of measure.", nameof(unit));
        if (quantity <= 0 || decimal.Round(quantity, Product.QuantityScale) != quantity)
            throw new DomainValidationException("stock.quantity_invalid",
                $"The quantity must be more than zero, with at most {Product.QuantityScale} decimal places.");
        if (!unit.Accepts(quantity))
            throw new DomainValidationException("stock.quantity_invalid", $"{product.Sku} is counted in {unit.Code}: use a whole number.");
        if (!warehouse.IsActive)
            throw new DomainRuleViolationException("warehouse.inactive", $"Warehouse '{warehouse.Code}' is deactivated: no stock can move there.");
        if (!product.IsActive && type.OnHandDirection() > 0 && type != MovementType.TransferIn)
            throw new DomainRuleViolationException("product.inactive",
                $"Product '{product.Sku}' is deactivated: its remaining stock can leave, but no new stock can arrive.");

        var isAdjustment = type is MovementType.AdjustmentIn or MovementType.AdjustmentOut;
        if (isAdjustment && reason is null)
            throw new DomainValidationException("stock.reason_required", "Adjustments need a reason (damaged, lost, found, count correction).");
        if (reason is { IsActive: false })
            throw new DomainRuleViolationException("stock.reason_inactive", $"Reason '{reason.Code}' is no longer in use.");

        return new StockChange(product.Id, warehouse.Id, type, quantity, isAdjustment ? reason!.Id : null, transferId, reservationId,
            Optional(reference, StockMovement.ReferenceMaxLength, "reference"), Optional(note, StockMovement.NoteMaxLength, "note"),
            actorId, occurredAtUtc);
    }

    private static string? Optional(string? text, int maxLength, string what)
    {
        var value = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        if (value?.Length > maxLength)
            throw new DomainValidationException("stock.text_too_long", $"Keep the {what} to {maxLength} characters.");
        return value;
    }

    /// <summary>
    /// The movement that closes a reservation (Release, Consume, Expire). Its product, warehouse and quantity come from
    /// the reservation, checked when it was made, so there is nothing left to validate.
    /// </summary>
    internal static StockChange Closing(Guid productId, Guid warehouseId, decimal quantity, MovementType type, Guid reservationId,
        string? reference, Guid actorId, DateTimeOffset occurredAtUtc)
    {
        if (!type.IsReservation() || type == MovementType.Reserve)
            throw new ArgumentException("Only Release, Consume and Expire close a reservation.", nameof(type));
        return new StockChange(productId, warehouseId, type, quantity, null, null, reservationId, reference, null, actorId, occurredAtUtc);
    }

    internal StockMovement ToMovement(decimal onHandAfter, decimal reservedAfter) => new(this, onHandAfter, reservedAfter);
}
