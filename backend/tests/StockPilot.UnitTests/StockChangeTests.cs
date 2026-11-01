using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.StockPilot.Domain;

namespace StockPilot.UnitTests;

public sealed class StockChangeTests
{
    private static readonly FixedTimeProvider Clock = new(new DateTimeOffset(2026, 10, 31, 9, 0, 0, TimeSpan.Zero));
    private static readonly ProductCategory Electronics = new(1, "ELECTRONICS", "Electronics");
    private static readonly UnitOfMeasure Each = new(1, "EA", "Each", allowsFractions: false);
    private static readonly UnitOfMeasure Kilogram = new(3, "KG", "Kilogram", allowsFractions: true);
    private static readonly AdjustmentReason Damaged = new(1, "DAMAGED", "Damaged");
    private static readonly Guid Actor = Guid.NewGuid();

    private static Product Laptop(UnitOfMeasure? unit = null) => new("LAP-001", "Laptop", null, Electronics, unit ?? Each, 0, Clock);
    private static Warehouse Pune() => new("WH-PUN", "Pune", null, Clock);

    private static StockChange Change(MovementType type, decimal quantity, Product? product = null, Warehouse? warehouse = null,
        AdjustmentReason? reason = null, UnitOfMeasure? unit = null, string? reference = null)
    {
        var p = product ?? Laptop(unit);
        return StockChange.Create(p, unit ?? Each, warehouse ?? Pune(), type, quantity, reason, reference, null, Actor, Clock);
    }

    [Theory]
    [InlineData(MovementType.Receipt, 1)]
    [InlineData(MovementType.AdjustmentIn, 1)]
    [InlineData(MovementType.TransferIn, 1)]
    [InlineData(MovementType.Issue, -1)]
    [InlineData(MovementType.AdjustmentOut, -1)]
    [InlineData(MovementType.TransferOut, -1)]
    [InlineData(MovementType.Consume, -1)]
    [InlineData(MovementType.Reserve, 0)]
    [InlineData(MovementType.Release, 0)]
    [InlineData(MovementType.Expire, 0)]
    public void EveryMovementType_HasADirection(MovementType type, int direction) => Assert.Equal(direction, type.OnHandDirection());

    [Fact]
    public void TheQuantity_IsPositive_TheTypeGivesTheSign()
    {
        Assert.Equal(-3, Change(MovementType.Issue, 3).OnHandDelta);
        Assert.Equal(3, Change(MovementType.Receipt, 3).OnHandDelta);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1.0001)]
    public void Quantity_MustBePositive_WithAtMostThreeDecimals(decimal quantity) =>
        Assert.Equal("stock.quantity_invalid",
            Assert.Throws<DomainValidationException>(() => Change(MovementType.Receipt, quantity, unit: Kilogram)).Code);

    [Fact]
    public void WholeNumberUnits_RefuseFractions_FractionalUnitsDont()
    {
        Assert.Equal("stock.quantity_invalid", Assert.Throws<DomainValidationException>(() => Change(MovementType.Receipt, 1.5m)).Code);
        Assert.Equal(1.5m, Change(MovementType.Receipt, 1.5m, unit: Kilogram).Quantity);
    }

    [Fact]
    public void InactiveWarehouse_AllowsNoMovement()
    {
        var closed = Pune();
        closed.Deactivate(holdsStock: false, Clock);

        foreach (var type in new[] { MovementType.Receipt, MovementType.Issue })
            Assert.Equal("warehouse.inactive", Assert.Throws<DomainRuleViolationException>(() => Change(type, 1, warehouse: closed)).Code);
    }

    [Fact]
    public void InactiveProduct_CanLoseStock_ButNotGainIt()
    {
        var discontinued = Laptop();
        discontinued.Deactivate(Clock);

        Assert.Equal(MovementType.Issue, Change(MovementType.Issue, 1, product: discontinued).Type);
        Assert.Equal(MovementType.AdjustmentOut, Change(MovementType.AdjustmentOut, 1, product: discontinued, reason: Damaged).Type);
        Assert.Equal("product.inactive", Assert.Throws<DomainRuleViolationException>(() => Change(MovementType.Receipt, 1, product: discontinued)).Code);
        Assert.Equal("product.inactive",
            Assert.Throws<DomainRuleViolationException>(() => Change(MovementType.AdjustmentIn, 1, product: discontinued, reason: Damaged)).Code);
    }

    [Fact]
    public void Adjustments_NeedAReason_OtherMovementsIgnoreIt()
    {
        Assert.Equal("stock.reason_required", Assert.Throws<DomainValidationException>(() => Change(MovementType.AdjustmentOut, 1)).Code);
        Assert.Equal(Damaged.Id, Change(MovementType.AdjustmentOut, 1, reason: Damaged).AdjustmentReasonId);
        Assert.Null(Change(MovementType.Receipt, 1, reason: Damaged).AdjustmentReasonId);
    }

    [Fact]
    public void InactiveReason_IsRefused()
    {
        var retired = new AdjustmentReason(9, "OLD", "Old reason", isActive: false);

        Assert.Equal("stock.reason_inactive",
            Assert.Throws<DomainRuleViolationException>(() => Change(MovementType.AdjustmentIn, 1, reason: retired)).Code);
    }

    [Fact]
    public void Reference_IsTrimmed_AndLimited()
    {
        Assert.Equal("PO-1234", Change(MovementType.Receipt, 1, reference: "  PO-1234 ").Reference);
        Assert.Null(Change(MovementType.Receipt, 1, reference: "   ").Reference);
        Assert.Equal("stock.text_too_long",
            Assert.Throws<DomainValidationException>(() => Change(MovementType.Receipt, 1, reference: new string('R', 65))).Code);
    }

    [Fact]
    public void Warehouse_HoldingStock_CantBeDeactivated()
    {
        var pune = Pune();

        Assert.Equal("warehouse.has_stock", Assert.Throws<DomainRuleViolationException>(() => pune.Deactivate(holdsStock: true, Clock)).Code);
        pune.Deactivate(holdsStock: false, Clock);
        Assert.False(pune.IsActive);
    }
}
