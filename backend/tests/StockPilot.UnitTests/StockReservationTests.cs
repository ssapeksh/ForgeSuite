using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.StockPilot.Domain;

namespace StockPilot.UnitTests;

/// <summary>P2-5: what a reservation is allowed to be, and which ledger line each step writes.</summary>
public sealed class StockReservationTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly FixedTimeProvider Clock = new(Now);
    private static readonly ProductCategory Electronics = new(1, "ELECTRONICS", "Electronics");
    private static readonly UnitOfMeasure Each = new(1, "EA", "Each", allowsFractions: false);
    private static readonly Guid Actor = Guid.NewGuid();

    private static Product Laptop() => new("LAP-001", "Laptop", null, Electronics, Each, 0, Clock);
    private static Warehouse Pune() => new("WH-PUN", "Pune", null, Clock);

    private static ReservationPlan Plan(decimal quantity = 3, DateTimeOffset? expires = null, Product? product = null, Warehouse? warehouse = null) =>
        StockReservation.Plan(product ?? Laptop(), Each, warehouse ?? Pune(), quantity, " REQ-42 ", null, expires, Actor, Clock);

    [Fact]
    public void APlan_IsAnActiveReservation_AndAReserveChangeThatPointsAtIt()
    {
        var plan = Plan(expires: Now.AddDays(2));

        Assert.Equal((ReservationStatus.Active, 3m, "REQ-42", Now), (plan.Reservation.Status, plan.Reservation.Quantity, plan.Reservation.Reference, plan.Reservation.CreatedAtUtc));
        Assert.Equal(Now.AddDays(2), plan.Reservation.ExpiresAtUtc);
        Assert.Null(plan.Reservation.ClosedAtUtc);
        Assert.Equal((MovementType.Reserve, plan.Reservation.Id), (plan.Change.Type, plan.Change.ReservationId));
        Assert.Equal((0m, 3m), (plan.Change.OnHandDelta, plan.Change.ReservedDelta)); // held, not moved
    }

    [Fact]
    public void NoExpiry_HoldsUntilReleasedOrConsumed() => Assert.Null(Plan(expires: null).Reservation.ExpiresAtUtc);

    [Theory]
    [InlineData(0)]          // now is not the future
    [InlineData(-60)]
    [InlineData(90 * 24 * 60 + 1)]
    public void AnExpiry_MustBeInTheFuture_AndAtMost90DaysAway(int minutesFromNow) =>
        Assert.Equal("reservation.expiry_invalid",
            Assert.Throws<DomainValidationException>(() => Plan(expires: Now.AddMinutes(minutesFromNow))).Code);

    [Fact]
    public void ExactlyNinetyDays_IsAllowed() => Assert.Equal(Now.AddDays(90), Plan(expires: Now.AddDays(90)).Reservation.ExpiresAtUtc);

    [Fact]
    public void QuantityAndWarehouseRules_AreTheLedgersRules()
    {
        var closed = Pune();
        closed.Deactivate(holdsStock: false, Clock);

        Assert.Equal("stock.quantity_invalid", Assert.Throws<DomainValidationException>(() => Plan(quantity: 1.5m)).Code);
        Assert.Equal("warehouse.inactive", Assert.Throws<DomainRuleViolationException>(() => Plan(warehouse: closed)).Code);
    }

    [Theory]
    [InlineData(MovementType.Reserve, 1)]
    [InlineData(MovementType.Release, -1)]
    [InlineData(MovementType.Consume, -1)]
    [InlineData(MovementType.Expire, -1)]
    [InlineData(MovementType.Issue, 0)]
    [InlineData(MovementType.Receipt, 0)]
    public void EveryMovementType_HasAReservedDirection(MovementType type, int direction) => Assert.Equal(direction, type.ReservedDirection());

    [Theory]
    [InlineData(ReservationStatus.Released, MovementType.Release)]
    [InlineData(ReservationStatus.Consumed, MovementType.Consume)]
    [InlineData(ReservationStatus.Expired, MovementType.Expire)]
    public void EachEnding_HasItsLedgerLine(ReservationStatus outcome, MovementType movement) => Assert.Equal(movement, outcome.ClosingMovement());

    [Fact]
    public void Active_IsNotAnEnding() => Assert.Throws<ArgumentOutOfRangeException>(() => ReservationStatus.Active.ClosingMovement());

    [Fact]
    public void ReservationMovements_CantBeMadeWithoutAReservation() =>
        Assert.Throws<ArgumentException>(() => StockChange.Create(Laptop(), Each, Pune(), MovementType.Reserve, 1, null, null, null, Actor, Clock));

    // ---------- P5-2 (ADR-008): reservations held for another module's record ----------

    [Fact]
    public void AReservationForASource_RemembersWhichRecordAndLine_ByHandHasNone()
    {
        var request = Guid.NewGuid();
        var forRequest = StockReservation.Plan(Laptop(), Each, Pune(), 2, "FlowForge request", null, null, Actor, Clock,
            new ReservationSource("flowforge.request", request, 3)).Reservation;
        var byHand = Plan().Reservation;

        Assert.Equal(("flowforge.request", (Guid?)request, (int?)3), (forRequest.SourceType, forRequest.SourceId, forRequest.SourceLine));
        Assert.Equal((null, null, null), (byHand.SourceType, byHand.SourceId, byHand.SourceLine));
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("a-source-type-that-is-much-too-long", 1)]
    [InlineData("flowforge.request", 0)]
    public void ASourceNeedsATypeAndALineNumber(string type, int line) =>
        Assert.Throws<ArgumentException>(() => StockReservation.Plan(Laptop(), Each, Pune(), 2, null, null, null, Actor, Clock,
            new ReservationSource(type, Guid.NewGuid(), line)));
}
