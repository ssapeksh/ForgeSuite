using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.IncidentHub.Domain;

namespace IncidentHub.UnitTests;

/// <summary>P3-1b: the ADR-017 transition table, who may act, and what each transition records.</summary>
public sealed class IncidentLifecycleTests
{
    private static readonly DateTimeOffset Reported = new(2026, 11, 4, 10, 0, 0, TimeSpan.Zero);
    private static readonly IncidentCategory App = new(1, "APP", "Application");
    private static readonly IncidentCategory Security = new(IncidentCategory.SecurityId, "SEC", "Security");
    private static readonly SlaPolicy P1 = new(1, IncidentPriority.P1Critical, null, 15, 240, Reported.AddDays(-1));
    private static readonly SlaPolicy P2Security = new(5, IncidentPriority.P2High, IncidentCategory.SecurityId, 15, 240, Reported.AddDays(-1));
    private static readonly SlaPolicy P4 = new(4, IncidentPriority.P4Low, null, 1440, 7200, Reported.AddDays(-1));

    private static readonly IncidentActor Reporter = new(Guid.NewGuid(), IsSupport: false, IsAdmin: false);
    private static readonly IncidentActor Heidi = new(Guid.NewGuid(), IsSupport: true, IsAdmin: false);
    private static readonly IncidentActor Ivan = new(Guid.NewGuid(), IsSupport: true, IsAdmin: false);
    private static readonly IncidentActor Admin = new(Guid.NewGuid(), IsSupport: false, IsAdmin: true);
    private static readonly IncidentActor Stranger = new(Guid.NewGuid(), IsSupport: false, IsAdmin: false);

    private readonly FixedTimeProvider _clock = new(Reported);

    private Incident NewIncident() =>
        Incident.Report("Checkout is down", "502 on every payment.", App, IncidentPriority.P1Critical, P1, Reporter.UserId, _clock);

    /// <summary>An incident walked to <paramref name="status"/> the normal way: assigned to Heidi, who works it.</summary>
    private Incident At(IncidentStatus status)
    {
        var incident = NewIncident();
        if (status == IncidentStatus.New) return incident;
        incident.Assign(Heidi.UserId, Heidi, _clock);
        if (status == IncidentStatus.Assigned) return incident;
        incident.Start(Heidi, _clock);
        if (status == IncidentStatus.InProgress) return incident;
        incident.Resolve("Restarted the payment gateway.", Heidi, _clock);
        if (status == IncidentStatus.Resolved) return incident;
        incident.Close(Reporter, _clock);
        return incident;
    }

    // ---------- The whole transition table: every action from every status ----------

    public static TheoryData<string, IncidentStatus, IncidentStatus?> Table()
    {
        // (action, from) → the status it ends in, or null when the transition isn't allowed (409).
        var allowed = new Dictionary<(string, IncidentStatus), IncidentStatus>
        {
            [("assign", IncidentStatus.New)] = IncidentStatus.Assigned,
            [("assign", IncidentStatus.Assigned)] = IncidentStatus.Assigned,
            [("assign", IncidentStatus.InProgress)] = IncidentStatus.Assigned,
            [("start", IncidentStatus.Assigned)] = IncidentStatus.InProgress,
            [("resolve", IncidentStatus.InProgress)] = IncidentStatus.Resolved,
            [("reopen", IncidentStatus.Resolved)] = IncidentStatus.InProgress,
            [("close", IncidentStatus.Resolved)] = IncidentStatus.Closed,
            [("triage", IncidentStatus.New)] = IncidentStatus.New,
            [("triage", IncidentStatus.Assigned)] = IncidentStatus.Assigned,
            [("triage", IncidentStatus.InProgress)] = IncidentStatus.InProgress,
        };
        var data = new TheoryData<string, IncidentStatus, IncidentStatus?>();
        foreach (var action in new[] { "assign", "start", "resolve", "reopen", "close", "triage" })
            foreach (var from in Enum.GetValues<IncidentStatus>())
                data.Add(action, from, allowed.TryGetValue((action, from), out var to) ? to : null);
        return data; // 6 actions × 5 statuses = 30 cases
    }

    [Theory]
    [MemberData(nameof(Table))]
    public void EveryActionFromEveryStatus_FollowsTheTable(string action, IncidentStatus from, IncidentStatus? expected)
    {
        var incident = At(from);
        void Act()
        {
            // An Admin may do everything a person can, so only the status decides here.
            switch (action)
            {
                case "assign": incident.Assign(Ivan.UserId, Admin, _clock); break;
                case "start": incident.Start(Admin, _clock); break;
                case "resolve": incident.Resolve("Fixed.", Admin, _clock); break;
                case "reopen": incident.Reopen("Still broken.", Admin, _clock); break;
                case "close": incident.Close(Admin, _clock); break;
                case "triage": incident.Triage(IncidentPriority.P4Low, App, P4, "Only one user affected.", Admin, _clock); break;
            }
        }

        if (expected is { } to)
        {
            Act();
            Assert.Equal(to, incident.Status);
            Assert.Equal((from, to), (incident.StatusHistory[^1].FromStatus ?? from, incident.StatusHistory[^1].ToStatus));
        }
        else
        {
            Assert.Equal("incident.invalid_transition", Assert.Throws<DomainRuleViolationException>(Act).Code);
            Assert.Equal(from, incident.Status);
        }
    }

    // ---------- Who may act ----------

    [Fact]
    public void OnlySupport_AssignsAndTriages()
    {
        var incident = NewIncident();

        Assert.Equal("incident.support_only", Assert.Throws<DomainForbiddenException>(() => incident.Assign(Heidi.UserId, Reporter, _clock)).Code);
        Assert.Equal("incident.support_only",
            Assert.Throws<DomainForbiddenException>(() => incident.Triage(IncidentPriority.P4Low, App, P4, "x", Reporter, _clock)).Code);
    }

    [Fact]
    public void OnlyTheAssignee_OrAnAdmin_StartsAndResolves()
    {
        var incident = At(IncidentStatus.Assigned); // Heidi's

        Assert.Equal("incident.not_assignee", Assert.Throws<DomainForbiddenException>(() => incident.Start(Ivan, _clock)).Code);
        incident.Start(Heidi, _clock);
        Assert.Equal("incident.not_assignee", Assert.Throws<DomainForbiddenException>(() => incident.Resolve("Fixed.", Ivan, _clock)).Code);
        incident.Resolve("Fixed.", Admin, _clock);
        Assert.Equal(IncidentStatus.Resolved, incident.Status);
    }

    [Fact]
    public void TheReporterOrSupport_ReopenAndClose_NobodyElse()
    {
        var incident = At(IncidentStatus.Resolved);

        Assert.Equal("incident.not_allowed", Assert.Throws<DomainForbiddenException>(() => incident.Close(Stranger, _clock)).Code);
        Assert.Equal("incident.not_allowed", Assert.Throws<DomainForbiddenException>(() => incident.Reopen("No.", Stranger, _clock)).Code);
        incident.Reopen("Payments fail again.", Reporter, _clock);
        incident.Resolve("Replaced the certificate.", Heidi, _clock);
        incident.Close(Ivan, _clock); // any support agent, not just the assignee
        Assert.Equal(IncidentStatus.Closed, incident.Status);
    }

    // ---------- What each transition records ----------

    [Fact]
    public void TheFirstAssignment_MeetsTheResponseTarget_ReassigningDoesntMoveIt()
    {
        var incident = NewIncident();

        _clock.Advance(TimeSpan.FromMinutes(10));
        incident.Assign(Heidi.UserId, Heidi, _clock);
        _clock.Advance(TimeSpan.FromMinutes(30));
        incident.Assign(Ivan.UserId, Heidi, _clock);

        Assert.Equal(Reported.AddMinutes(10), incident.FirstRespondedAtUtc);
        Assert.False(incident.IsOverdueAt(Reported.AddMinutes(60))); // responded in time; resolution due at 4 h
        Assert.Equal([(null, Heidi.UserId), (Heidi.UserId, Ivan.UserId)],
            incident.AssignmentHistory.Select(a => ((Guid?)a.PreviousAssigneeId, a.NewAssigneeId)));
        Assert.Equal("incident.already_assigned",
            Assert.Throws<DomainRuleViolationException>(() => incident.Assign(Ivan.UserId, Heidi, _clock)).Code);
    }

    [Fact]
    public void Reopening_ClearsResolvedAt_ButTheDeadlineStays_SoLateIsOverdue()
    {
        var incident = At(IncidentStatus.Resolved);
        Assert.NotNull(incident.ResolvedAtUtc);

        _clock.Advance(TimeSpan.FromHours(5)); // past the 4 h resolution deadline
        incident.Reopen("Payments fail again.", Reporter, _clock);

        Assert.Null(incident.ResolvedAtUtc);
        Assert.Equal(Reported.AddHours(4), incident.ResolutionDueAtUtc);
        Assert.True(incident.IsOverdueAt(_clock.GetUtcNow()));
        Assert.Equal("Payments fail again.", incident.StatusHistory[^1].Note);
    }

    [Fact]
    public void ResolveReopenAndTriage_NeedANote()
    {
        var incident = At(IncidentStatus.InProgress);

        Assert.Equal("incident.note_required", Assert.Throws<DomainValidationException>(() => incident.Resolve("  ", Heidi, _clock)).Code);
        Assert.Equal("incident.note_required",
            Assert.Throws<DomainValidationException>(() => incident.Triage(IncidentPriority.P4Low, App, P4, "", Heidi, _clock)).Code);
    }

    [Fact]
    public void Triage_RecalculatesFromTheReportTime_UnderTheNewPolicy()
    {
        var incident = NewIncident();
        _clock.Advance(TimeSpan.FromHours(2));

        incident.Triage(IncidentPriority.P2High, Security, P2Security, "Credential phishing, not an outage.", Heidi, _clock);

        Assert.Equal((IncidentPriority.P2High, IncidentCategory.SecurityId, (int?)5), (incident.Priority, incident.CategoryId, incident.SlaPolicyId));
        Assert.Equal((Reported.AddMinutes(15), Reported.AddHours(4)), (incident.ResponseDueAtUtc, incident.ResolutionDueAtUtc));
        Assert.True(incident.IsOverdueAt(_clock.GetUtcNow())); // nobody responded within 15 min of the REPORT
        Assert.Equal("Triaged: P1Critical → P2High, category → Security. Credential phishing, not an outage.", incident.StatusHistory[^1].Note);
        Assert.Equal("incident.triage_unchanged",
            Assert.Throws<DomainRuleViolationException>(() => incident.Triage(IncidentPriority.P2High, Security, P2Security, "again", Heidi, _clock)).Code);
    }

    [Fact]
    public void Triage_ToAPriorityWithoutAPolicy_RemovesTheSla()
    {
        var incident = NewIncident();

        incident.Triage(IncidentPriority.P4Low, App, policy: null, "No SLA for this kind.", Heidi, _clock);

        Assert.Equal(((DateTimeOffset?)null, (DateTimeOffset?)null, (int?)null),
            (incident.ResponseDueAtUtc, incident.ResolutionDueAtUtc, incident.SlaPolicyId));
    }

    [Fact]
    public void Comments_AreTrimmed_AndRefusedOnceClosed()
    {
        var incident = At(IncidentStatus.Resolved);

        Assert.Equal("Thanks, works now.", incident.Comment("  Thanks, works now. ", Reporter, _clock).Body);
        incident.Close(Reporter, _clock);
        Assert.Equal("incident.closed", Assert.Throws<DomainRuleViolationException>(() => incident.Comment("One more thing", Reporter, _clock)).Code);
    }
}
