using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.Modules.StockPilot.Domain;

/// <summary>Active until it's released, consumed or expired; then it never changes again.</summary>
public enum ReservationStatus
{
    Active,
    Released,
    Consumed,
    Expired,
}

/// <summary>
/// Stock held for someone (P2-5): it stays on hand but can't be issued, transferred or reserved again until the hold
/// ends. Released (given back), consumed (taken out of stock, whole reservation only, decision 2a) or expired (the
/// background job, P2-5b). Each step is a ledger line. The status is changed only by a guarded SQL update
/// (WHERE Status = 'Active'), so when release, consume and expiry race, exactly one of them wins.
/// </summary>
public sealed class StockReservation
{
    /// <summary>The furthest ahead an expiry may be set (decision 1a).</summary>
    public const int MaxDaysAhead = 90;

    private StockReservation()
    {
    }

    public Guid Id { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public decimal Quantity { get; private set; }
    public ReservationStatus Status { get; private set; }
    public string? Reference { get; private set; }
    public string? Note { get; private set; }

    /// <summary>When the hold lapses on its own; null: until released or consumed.</summary>
    public DateTimeOffset? ExpiresAtUtc { get; private set; }

    public Guid ActorId { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? ClosedAtUtc { get; private set; }

    /// <summary>Who released or consumed it; for an expiry, the person who made the reservation.</summary>
    public Guid? ClosedById { get; private set; }

    /// <summary>
    /// Checks a new reservation and returns it with its Reserve change. The quantity follows the product's unit; an
    /// expiry, if any, must be in the future and at most <see cref="MaxDaysAhead"/> days away. Whether enough is
    /// available is decided by the database when the change is applied (ADR-015).
    /// </summary>
    public static ReservationPlan Plan(Product product, UnitOfMeasure unit, Warehouse warehouse, decimal quantity,
        string? reference, string? note, DateTimeOffset? expiresAtUtc, Guid actorId, TimeProvider clock)
    {
        var now = clock.GetUtcNow();
        if (expiresAtUtc is { } expires && (expires <= now || expires > now.AddDays(MaxDaysAhead)))
            throw new DomainValidationException("reservation.expiry_invalid",
                $"An expiry must be in the future and at most {MaxDaysAhead} days away, or left out.");

        var id = Guid.NewGuid();
        var change = StockChange.Create(product, unit, warehouse, MovementType.Reserve, quantity, null, reference, note, actorId, now,
            reservationId: id);
        var reservation = new StockReservation
        {
            Id = id,
            ProductId = product.Id,
            WarehouseId = warehouse.Id,
            Quantity = change.Quantity,
            Status = ReservationStatus.Active,
            Reference = change.Reference,
            Note = change.Note,
            ExpiresAtUtc = expiresAtUtc?.ToUniversalTime(),
            ActorId = actorId,
            CreatedAtUtc = now,
        };
        return new ReservationPlan(reservation, change);
    }
}

/// <summary>A checked reservation and the Reserve change the ledger applies with it.</summary>
public sealed record ReservationPlan(StockReservation Reservation, StockChange Change);

public static class ReservationOutcomes
{
    /// <summary>The ledger line that records how a reservation ended.</summary>
    public static MovementType ClosingMovement(this ReservationStatus outcome) => outcome switch
    {
        ReservationStatus.Released => MovementType.Release,
        ReservationStatus.Consumed => MovementType.Consume,
        ReservationStatus.Expired => MovementType.Expire,
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), "A reservation ends Released, Consumed or Expired."),
    };
}
