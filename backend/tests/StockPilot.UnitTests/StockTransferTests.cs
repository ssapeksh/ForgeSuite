using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.StockPilot.Domain;

namespace StockPilot.UnitTests;

/// <summary>P2-4: a transfer is one checked plan with two halves that share its id and moment.</summary>
public sealed class StockTransferTests
{
    private static readonly FixedTimeProvider Clock = new(new DateTimeOffset(2026, 11, 1, 9, 0, 0, TimeSpan.Zero));
    private static readonly ProductCategory Electronics = new(1, "ELECTRONICS", "Electronics");
    private static readonly UnitOfMeasure Each = new(1, "EA", "Each", allowsFractions: false);
    private static readonly Guid Actor = Guid.NewGuid();

    private static Product Laptop() => new("LAP-001", "Laptop", null, Electronics, Each, 0, Clock);
    private static Warehouse Pune() => new("WH-PUN", "Pune", null, Clock);
    private static Warehouse Mumbai() => new("WH-MUM", "Mumbai", null, Clock);

    private static TransferPlan Plan(Product? product = null, Warehouse? from = null, Warehouse? to = null, decimal quantity = 2,
        string? reference = "  TR-7  ") =>
        StockTransfer.Plan(product ?? Laptop(), Each, from ?? Pune(), to ?? Mumbai(), quantity, reference, null, Actor, Clock);

    [Fact]
    public void APlan_IsAnOutAtTheSource_AndAnInAtTheDestination_ThatBelongTogether()
    {
        var (pune, mumbai) = (Pune(), Mumbai());

        var plan = Plan(from: pune, to: mumbai);

        Assert.Equal((MovementType.TransferOut, pune.Id, -2m), (plan.Out.Type, plan.Out.WarehouseId, plan.Out.OnHandDelta));
        Assert.Equal((MovementType.TransferIn, mumbai.Id, 2m), (plan.In.Type, plan.In.WarehouseId, plan.In.OnHandDelta));
        Assert.Equal(plan.Transfer.Id, plan.Out.TransferId);
        Assert.Equal(plan.Transfer.Id, plan.In.TransferId);
        Assert.Equal(Clock.GetUtcNow(), plan.Transfer.OccurredAtUtc);
        Assert.Equal(plan.Out.OccurredAtUtc, plan.In.OccurredAtUtc);
        Assert.Equal(0m, plan.Out.OnHandDelta + plan.In.OnHandDelta); // the product's total doesn't change
        Assert.Equal("TR-7", plan.Transfer.Reference);                 // the same text rules as movements
    }

    [Fact]
    public void TheSameWarehouse_TwiceIsRefused()
    {
        var pune = Pune();

        Assert.Equal("transfer.same_warehouse", Assert.Throws<DomainValidationException>(() => Plan(from: pune, to: pune)).Code);
    }

    [Fact]
    public void BothWarehouses_MustBeActive()
    {
        var closed = Pune();
        closed.Deactivate(holdsStock: false, Clock);

        Assert.Equal("warehouse.inactive", Assert.Throws<DomainRuleViolationException>(() => Plan(from: closed)).Code);
        Assert.Equal("warehouse.inactive", Assert.Throws<DomainRuleViolationException>(() => Plan(to: closed)).Code);
    }

    [Fact]
    public void ADiscontinuedProduct_CanBeRelocated_ButStillNotReceived()
    {
        var discontinued = Laptop();
        discontinued.Deactivate(Clock);

        Assert.Equal(MovementType.TransferIn, Plan(product: discontinued).In.Type); // decision 2a: nothing new arrives
        Assert.Equal("product.inactive", Assert.Throws<DomainRuleViolationException>(() =>
            StockChange.Create(discontinued, Each, Mumbai(), MovementType.Receipt, 1, null, null, null, Actor, Clock)).Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1.5)]
    public void TheQuantity_FollowsTheProductsUnit(decimal quantity) =>
        Assert.Equal("stock.quantity_invalid", Assert.Throws<DomainValidationException>(() => Plan(quantity: quantity)).Code);

    [Fact]
    public void TransferHalves_CantBeMadeWithoutATransfer()
    {
        // The public factory has no transfer id, so it can't produce half a transfer by accident.
        Assert.Throws<ArgumentException>(() =>
            StockChange.Create(Laptop(), Each, Pune(), MovementType.TransferOut, 1, null, null, null, Actor, Clock));
    }
}
