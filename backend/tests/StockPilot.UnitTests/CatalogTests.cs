using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.StockPilot.Domain;

namespace StockPilot.UnitTests;

public sealed class CatalogTests
{
    private static readonly FixedTimeProvider Clock = new(new DateTimeOffset(2026, 10, 31, 9, 0, 0, TimeSpan.Zero));
    private static readonly ProductCategory Electronics = new(1, "ELECTRONICS", "Electronics");
    private static readonly UnitOfMeasure Each = new(1, "EA", "Each", allowsFractions: false);
    private static readonly UnitOfMeasure Kilogram = new(3, "KG", "Kilogram", allowsFractions: true);

    private static Product Laptop(string sku = "LAP-001", decimal threshold = 5, UnitOfMeasure? unit = null) =>
        new(sku, "Laptop", null, Electronics, unit ?? Each, threshold, Clock);

    [Theory]
    [InlineData("lap-001", "LAP-001")]
    [InlineData("  PPR-A4  ", "PPR-A4")]
    [InlineData("x9", "X9")]
    public void Sku_IsTrimmedAndUpperCased(string typed, string stored) => Assert.Equal(stored, Laptop(typed).Sku);

    [Theory]
    [InlineData("")]
    [InlineData("A")] // too short
    [InlineData("LAP 001")] // space
    [InlineData("LAP_001")] // underscore
    [InlineData("-LAP")] // hyphen at the start
    [InlineData("LAP--001")] // two hyphens
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456")] // 33 characters
    public void Sku_RejectsAnythingButLettersDigitsAndSingleHyphens(string sku)
    {
        var error = Assert.Throws<DomainValidationException>(() => Laptop(sku));
        Assert.Equal("product.sku_invalid", error.Code);
    }

    [Fact]
    public void Threshold_InWholeNumberUnits_MustBeWhole()
    {
        var error = Assert.Throws<DomainValidationException>(() => Laptop(threshold: 2.5m));
        Assert.Equal("product.threshold_invalid", error.Code);
    }

    [Fact]
    public void Threshold_InFractionalUnits_AllowsThreeDecimals_ButNotFour()
    {
        Assert.Equal(7.125m, Laptop(sku: "CLN-001", threshold: 7.125m, unit: Kilogram).ReorderThreshold);
        Assert.Throws<DomainValidationException>(() => Laptop(sku: "CLN-002", threshold: 7.1255m, unit: Kilogram));
    }

    [Fact]
    public void Threshold_CantBeNegative() =>
        Assert.Equal("product.threshold_invalid", Assert.Throws<DomainValidationException>(() => Laptop(threshold: -1)).Code);

    [Fact]
    public void Create_WithAnInactiveUnit_IsRefused()
    {
        var retired = new UnitOfMeasure(9, "DOZ", "Dozen", allowsFractions: false, isActive: false);

        Assert.Equal("product.unit_inactive", Assert.Throws<DomainRuleViolationException>(() => Laptop(unit: retired)).Code);
    }

    [Fact]
    public void InactiveCategory_CantBeChosen_ButAProductAlreadyInItCanStillBeEdited()
    {
        var retired = new ProductCategory(1, "ELECTRONICS", "Electronics", isActive: false); // same id as Laptop's category
        var other = new ProductCategory(2, "OLD", "Old stuff", isActive: false);
        var laptop = Laptop();

        laptop.Update("Laptop, 16 GB", null, retired, Each, 5, Clock); // keeps its category: allowed

        Assert.Equal("Laptop, 16 GB", laptop.Name);
        Assert.Equal("product.category_inactive",
            Assert.Throws<DomainRuleViolationException>(() => laptop.Update("Laptop", null, other, Each, 5, Clock)).Code);
    }

    [Fact]
    public void Update_TrimsText_StampsTheTime_AndDropsABlankDescription()
    {
        var laptop = Laptop();
        Clock.Advance(TimeSpan.FromHours(1));

        laptop.Update("  Laptop 14  ", "   ", Electronics, Each, 3, Clock);

        Assert.Equal("Laptop 14", laptop.Name);
        Assert.Null(laptop.Description);
        Assert.Equal(Clock.GetUtcNow(), laptop.UpdatedAtUtc);
        Assert.True(laptop.UpdatedAtUtc > laptop.CreatedAtUtc);
    }

    [Fact]
    public void Deactivate_AndReactivate_AreSafeToRepeat()
    {
        var laptop = Laptop();

        laptop.Deactivate(Clock);
        laptop.Deactivate(Clock);
        Assert.False(laptop.IsActive);

        laptop.Reactivate(Clock);
        laptop.Reactivate(Clock);
        Assert.True(laptop.IsActive);
    }

    [Theory]
    [InlineData("wh-pun", "WH-PUN")]
    [InlineData(" WH-MUM ", "WH-MUM")]
    public void WarehouseCode_IsNormalisedLikeASku(string typed, string stored) =>
        Assert.Equal(stored, new Warehouse(typed, "Pune", null, Clock).Code);

    [Fact]
    public void WarehouseCode_LongerThan16_IsRefused() =>
        Assert.Equal("warehouse.code_invalid",
            Assert.Throws<DomainValidationException>(() => new Warehouse("WH-0123456789ABCD", "Too long", null, Clock)).Code);

    [Theory]
    [InlineData(1, true)]
    [InlineData(2.5, false)]
    [InlineData(0, true)]
    public void Each_AcceptsOnlyWholeQuantities(decimal quantity, bool accepted) => Assert.Equal(accepted, Each.Accepts(quantity));
}
