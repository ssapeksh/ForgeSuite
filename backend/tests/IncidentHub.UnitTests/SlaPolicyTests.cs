using ForgeSuite.Modules.IncidentHub.Domain;

namespace IncidentHub.UnitTests;

/// <summary>ADR-017: which SLA policy applies, and the 24/7 deadline arithmetic.</summary>
public sealed class SlaPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 3, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Earlier = Now.AddDays(-1);
    private const int App = 1, Security = IncidentCategory.SecurityId;

    [Fact]
    public void Deadlines_AreTheTargetsAddedToTheStart_AroundTheClock()
    {
        var policy = new SlaPolicy(1, IncidentPriority.P1Critical, null, 15, 240, Earlier);
        var friday = new DateTimeOffset(2026, 11, 6, 22, 50, 0, TimeSpan.Zero);

        var deadlines = policy.DeadlinesFrom(friday);

        // 24/7: no business hours, no weekend pause; midnight and the weekend don't matter.
        Assert.Equal(new DateTimeOffset(2026, 11, 6, 23, 5, 0, TimeSpan.Zero), deadlines.ResponseDueAtUtc);
        Assert.Equal(new DateTimeOffset(2026, 11, 7, 2, 50, 0, TimeSpan.Zero), deadlines.ResolutionDueAtUtc);
    }

    [Fact]
    public void ACategoryPolicy_BeatsThePrioritysDefault()
    {
        var fallback = new SlaPolicy(2, IncidentPriority.P2High, null, 30, 480, Earlier);
        var security = new SlaPolicy(5, IncidentPriority.P2High, Security, 15, 240, Earlier);

        Assert.Same(security, SlaPolicy.Choose([fallback, security], IncidentPriority.P2High, Security, Now));
        Assert.Same(fallback, SlaPolicy.Choose([fallback, security], IncidentPriority.P2High, App, Now));
    }

    [Fact]
    public void DisabledOrNotYetEffective_DoesntApply_SoTheDefaultDoes()
    {
        var fallback = new SlaPolicy(2, IncidentPriority.P2High, null, 30, 480, Earlier);
        var disabled = new SlaPolicy(5, IncidentPriority.P2High, Security, 15, 240, Earlier, isEnabled: false);
        var tomorrow = new SlaPolicy(6, IncidentPriority.P2High, Security, 10, 120, Now.AddDays(1));

        Assert.Same(fallback, SlaPolicy.Choose([fallback, disabled, tomorrow], IncidentPriority.P2High, Security, Now));
    }

    [Fact]
    public void AnotherPrioritysPolicy_NeverApplies_AndNoneMeansNoSla()
    {
        var p1 = new SlaPolicy(1, IncidentPriority.P1Critical, null, 15, 240, Earlier);

        Assert.Null(SlaPolicy.Choose([p1], IncidentPriority.P4Low, App, Now));
    }

    [Theory]
    [InlineData(0, 60)]
    [InlineData(60, 30)]
    public void Targets_MustBePositive_AndResolutionNotBeforeResponse(int response, int resolution) =>
        Assert.Throws<ArgumentException>(() => new SlaPolicy(9, IncidentPriority.P3Medium, null, response, resolution, Earlier));

    [Fact]
    public void TheSeed_HasExactlyOneDefaultPerPriority()
    {
        var defaults = SlaPolicy.Seed.Where(p => p.CategoryId is null).Select(p => p.Priority).ToList();

        Assert.Equal(Enum.GetValues<IncidentPriority>().Order(), defaults.Order());
    }
}
