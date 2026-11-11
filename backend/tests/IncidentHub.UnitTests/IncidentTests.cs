using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.IncidentHub.Domain;

namespace IncidentHub.UnitTests;

/// <summary>ADR-017, P3-1a: reporting an incident and its SLA snapshot.</summary>
public sealed class IncidentTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 3, 10, 0, 0, TimeSpan.Zero);
    private static readonly IncidentCategory App = new(1, "APP", "Application");
    private static readonly SlaPolicy P1 = new(1, IncidentPriority.P1Critical, null, 15, 240, Now.AddDays(-1));
    private static readonly Guid Reporter = Guid.NewGuid();

    private static Incident Report(SlaPolicy? policy = null, IncidentCategory? category = null, string title = "Checkout is down",
        IncidentPriority priority = IncidentPriority.P1Critical, FixedTimeProvider? clock = null) =>
        Incident.Report(title, "Every payment fails with 502.", category ?? App, priority, policy, Reporter, clock ?? new FixedTimeProvider(Now));

    [Fact]
    public void Report_CopiesTheDeadlines_StartsNew_AndRecordsIt()
    {
        var incident = Report(P1);

        Assert.Equal((IncidentStatus.New, Reporter, (int?)1), (incident.Status, incident.ReportedBy, incident.SlaPolicyId));
        Assert.Equal((Now.AddMinutes(15), Now.AddHours(4)), (incident.ResponseDueAtUtc, incident.ResolutionDueAtUtc));
        var created = Assert.Single(incident.StatusHistory);
        Assert.Equal(((IncidentStatus?)null, IncidentStatus.New, Reporter, "Reported"),
            (created.FromStatus, created.ToStatus, created.ActorId, created.Note));
    }

    [Fact]
    public void WithoutAPolicy_ThereAreNoDeadlines_AndTheHistorySaysSo()
    {
        var incident = Report(policy: null);

        Assert.Equal(((DateTimeOffset?)null, (DateTimeOffset?)null), (incident.ResponseDueAtUtc, incident.ResolutionDueAtUtc));
        Assert.Equal("Reported; no SLA policy applies", Assert.Single(incident.StatusHistory).Note);
        Assert.False(incident.IsOverdueAt(Now.AddYears(1))); // no deadline, never overdue
    }

    [Fact]
    public void TheSnapshot_DoesntMove_WhenTimePasses() // the clock that matters is the one at reporting time
    {
        var clock = new FixedTimeProvider(Now);
        var incident = Report(P1, clock: clock);

        clock.Advance(TimeSpan.FromHours(10));

        Assert.Equal(Now.AddHours(4), incident.ResolutionDueAtUtc);
    }

    [Theory]
    [InlineData(14, false)] // before the response deadline
    [InlineData(16, true)]  // no response yet, response deadline passed
    [InlineData(241, true)] // resolution deadline passed too
    public void Overdue_WhenAnUnmetDeadlineHasPassed(int minutesLater, bool overdue) =>
        Assert.Equal(overdue, Report(P1).IsOverdueAt(Now.AddMinutes(minutesLater)));

    [Fact]
    public void ARetiredCategory_CantBeChosen()
    {
        var retired = new IncidentCategory(9, "OLD", "Old systems", isActive: false);

        var error = Assert.Throws<DomainRuleViolationException>(() => Report(P1, retired));

        Assert.Equal("incident.category_inactive", error.Code);
    }

    [Theory]
    [InlineData("  ")]
    [InlineData("ab")]
    public void TheTitle_IsTrimmed_AndNeedsThreeCharacters(string title)
    {
        var error = Assert.Throws<DomainValidationException>(() => Report(P1, title: title));

        Assert.Equal("incident.title_invalid", error.Code);
        Assert.Equal("Printer jam", Report(P1, title: "  Printer jam ").Title);
    }

    [Fact]
    public void APolicyForAnotherPriority_IsAProgrammingError() =>
        Assert.Throws<ArgumentException>(() => Report(P1, priority: IncidentPriority.P4Low));

    [Fact]
    public void TheNumber_IsShownWithItsPrefix() => Assert.Equal("INC-1001", Incident.FormatNumber(1001));

    // ---------- P5-3 (ADR-008): incidents another module reports ----------

    [Fact]
    public void AnIncidentFromAnotherModule_RemembersItsSource_OneReportedByAPersonHasNone()
    {
        var request = Guid.NewGuid().ToString("D");
        var fromFlowForge = Incident.Report("Stock shortage: Repair line 3", "Line 2: 2 of 4 available.", App, IncidentPriority.P2High, null,
            Reporter, new FixedTimeProvider(Now), new IncidentSource("flowforge.request", request));

        Assert.Equal(("flowforge.request", request), (fromFlowForge.SourceModule, fromFlowForge.SourceReference));
        Assert.Equal((null, null), (Report().SourceModule, Report().SourceReference));
    }

    [Theory]
    [InlineData("", "ref")]
    [InlineData("flowforge.request", " ")]
    [InlineData("a-module-name-that-is-much-too-long", "ref")]
    public void ASourceNeedsAModuleAndAReference(string module, string reference) =>
        Assert.Throws<ArgumentException>(() => Incident.Report("Stock shortage", "Short.", App, IncidentPriority.P3Medium, null, Reporter,
            new FixedTimeProvider(Now), new IncidentSource(module, reference)));
}
