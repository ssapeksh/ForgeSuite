using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.Modules.Core;
using ForgeSuite.Modules.IncidentHub.Api.Contracts;
using ForgeSuite.Modules.IncidentHub.Application;
using ForgeSuite.Modules.IncidentHub.Domain;
using ForgeSuite.Modules.IncidentHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.IntegrationTests.IncidentHub;

/// <summary>
/// Phase 3 · P3-2 (ADR-017 §7): SLA queues, the escalation job (run explicitly; the test host switches its timer off),
/// targets up the reporting chain, visibility for those escalated to, manual escalation.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class EscalationTests(ForgeSuiteApiFactory factory) : IAsyncLifetime
{
    private const string HeidiSubject = "de000000-0000-4000-8000-000000000009"; // Support Engineer
    private const string CarolSubject = "de000000-0000-4000-8000-000000000003"; // IT Manager, not a SupportAgent
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private HttpClient _heidi = null!;
    private Guid _heidiId;

    public async Task InitializeAsync()
    {
        await factory.Services.SeedDemoOrganizationAsync(); // Heidi → Support Lead (Ivan) → IT Manager (Carol) → Head of IT
        _heidi = factory.CreateClientAs(HeidiSubject, Roles.Requester, Roles.SupportAgent);
        var team = await _heidi.GetFromJsonAsync<List<AssigneeDto>>("/api/incidents/assignees", Json);
        _heidiId = team!.Single(m => m.DisplayName.StartsWith("Heidi")).UserId;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private HttpClient NewReporter() => factory.CreateClientAs($"escalation-reporter-{Guid.NewGuid():N}", Roles.Requester);

    [Fact]
    public async Task TheJob_RecordsTheDueStages_UpTheReportingChain_AndNeverTwice()
    {
        var reporter = NewReporter();
        var incident = await AssignedToHeidiAsync(reporter);
        await SetClockAsync(incident.Id, reportedAgo: TimeSpan.FromHours(4.5), respondedAfter: TimeSpan.FromMinutes(5)); // 112 % of 4 h

        await RunJobAsync();
        await RunJobAsync(); // a second run (or a second API instance) finds nothing new

        Assert.Equal(
            [(SlaTargetType.Resolution, 1, "Warning (80 % of the resolution target): escalated to Support Engineer"),
             (SlaTargetType.Resolution, 2, "Breached (100 % of the resolution target): escalated to Support Lead")],
            (await EscalationsAsync(reporter, incident.Id)).Select(e => (e.TargetType, e.Stage, e.Action)));

        await SetClockAsync(incident.Id, reportedAgo: TimeSpan.FromHours(7), respondedAfter: TimeSpan.FromMinutes(5)); // 175 %
        await RunJobAsync();

        var critical = (await EscalationsAsync(reporter, incident.Id)).Last();
        Assert.Equal((3, EscalationTrigger.System, (Guid?)null), (critical.Stage, critical.TriggeredBy, critical.ActorId));
        Assert.EndsWith("escalated to IT Manager", critical.Action);
    }

    [Fact]
    public async Task WhoItWasEscalatedTo_CanSeeIt_EveryoneElseStillGets404()
    {
        var reporter = NewReporter();
        var incident = await AssignedToHeidiAsync(reporter);
        var carol = factory.CreateClientAs(CarolSubject, Roles.Requester); // IT Manager, no SupportAgent role
        Assert.Equal(HttpStatusCode.NotFound, (await carol.GetAsync($"/api/incidents/{incident.Id}")).StatusCode);

        await SetClockAsync(incident.Id, reportedAgo: TimeSpan.FromHours(7), respondedAfter: TimeSpan.FromMinutes(5));
        await RunJobAsync(); // stage 3 goes to the IT Manager

        Assert.Equal(HttpStatusCode.OK, (await carol.GetAsync($"/api/incidents/{incident.Id}")).StatusCode);
        Assert.Contains((await carol.GetFromJsonAsync<PagedResult<IncidentDto>>("/api/incidents/escalated-to-me", Json))!.Items, i => i.Id == incident.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await NewReporter().GetAsync($"/api/incidents/{incident.Id}")).StatusCode);
    }

    [Fact]
    public async Task AnUnassignedIncident_EscalatesToTheSupportQueue()
    {
        var reporter = NewReporter();
        var incident = await ReportAsync(reporter);
        await SetClockAsync(incident.Id, reportedAgo: TimeSpan.FromMinutes(16), respondedAfter: null); // 107 % of the 15 min response target

        await RunJobAsync();

        var escalations = await EscalationsAsync(reporter, incident.Id);
        Assert.Equal([1, 2], escalations.Where(e => e.TargetType == SlaTargetType.Response).Select(e => e.Stage));
        Assert.All(escalations, e => Assert.Null(e.TargetPositionId));
        Assert.EndsWith("support queue (no assignee)", escalations[0].Action);
    }

    [Fact]
    public async Task TwoJobsAtOnce_LikeTwoApiInstances_RecordEachStageOnce()
    {
        var reporter = NewReporter();
        var ids = new List<Guid>();
        for (var i = 0; i < 8; i++)
        {
            var incident = await ReportAsync(reporter);
            await SetClockAsync(incident.Id, reportedAgo: TimeSpan.FromHours(7), respondedAfter: null); // every stage of both targets is due
            ids.Add(incident.Id);
        }

        await Task.WhenAll(RunJobAsync(), RunJobAsync(), RunJobAsync());

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IncidentHubDbContext>();
        var counts = await db.EscalationRecords.Where(e => ids.Contains(e.IncidentId)).GroupBy(e => e.IncidentId).Select(g => g.Count()).ToListAsync();
        Assert.Equal(Enumerable.Repeat(6, 8), counts); // 3 stages × 2 targets, never more (the unique index)
    }

    [Fact]
    public async Task EscalatingByHand_TakesTheNextStage_UntilThereAreNoneLeft()
    {
        var reporter = NewReporter();
        var incident = await AssignedToHeidiAsync(reporter);

        Assert.Equal(HttpStatusCode.Forbidden, (await reporter.PostAsJsonAsync($"/api/incidents/{incident.Id}/escalate", new { reason = "Please" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _heidi.PostAsJsonAsync($"/api/incidents/{incident.Id}/escalate", new { reason = "" })).StatusCode);

        for (var stage = 1; stage <= 3; stage++)
        {
            var response = await _heidi.PostAsJsonAsync($"/api/incidents/{incident.Id}/escalate", new { reason = "The customer is a hospital." });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var record = (await response.Content.ReadFromJsonAsync<EscalationRecordDto>(Json))!;
            Assert.Equal((stage, EscalationTrigger.Manual, (Guid?)_heidiId), (record.Stage, record.TriggeredBy, record.ActorId));
        }

        await AssertProblemAsync(await _heidi.PostAsJsonAsync($"/api/incidents/{incident.Id}/escalate", new { reason = "Again" }),
            HttpStatusCode.Conflict, "incident.fully_escalated");
    }

    [Fact]
    public async Task TheQueues_OverdueAndApproaching()
    {
        var reporter = NewReporter();
        var fresh = await ReportAsync(reporter);  // P1: response due in 15 min
        var late = await ReportAsync(reporter);
        await SetClockAsync(late.Id, reportedAgo: TimeSpan.FromHours(5), respondedAfter: null);

        var overdue = (await reporter.GetFromJsonAsync<PagedResult<IncidentDto>>("/api/incidents/sla/overdue?pageSize=100", Json))!.Items;
        Assert.Contains(overdue, i => i.Id == late.Id);
        Assert.DoesNotContain(overdue, i => i.Id == fresh.Id);

        var soon = (await reporter.GetFromJsonAsync<PagedResult<IncidentDto>>("/api/incidents/sla/approaching?withinMinutes=20", Json))!.Items;
        var later = (await reporter.GetFromJsonAsync<PagedResult<IncidentDto>>("/api/incidents/sla/approaching?withinMinutes=10", Json))!.Items;
        Assert.Equal([fresh.Id], soon.Select(i => i.Id));
        Assert.Empty(later);
        Assert.Equal(HttpStatusCode.BadRequest, (await reporter.GetAsync("/api/incidents/sla/approaching?withinMinutes=0")).StatusCode);
    }

    // ---------- helpers ----------

    private static async Task<IncidentDto> ReportAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/incidents",
            new { title = "Checkout is down", description = "502 on every payment.", categoryId = 1, priority = "P1Critical" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<IncidentDto>(Json))!;
    }

    private async Task<IncidentDto> AssignedToHeidiAsync(HttpClient reporter)
    {
        var incident = await ReportAsync(reporter);
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/incidents/{incident.Id}/assign") { Content = JsonContent.Create(new { assigneeId = _heidiId }) };
        request.Headers.TryAddWithoutValidation("If-Match", incident.ETag);
        var response = await _heidi.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<IncidentDto>(Json))!;
    }

    /// <summary>
    /// Moves the incident's clock back: reported <paramref name="reportedAgo"/>, deadlines P1 (15 min / 4 h) from then,
    /// responded <paramref name="respondedAfter"/> the report (or not at all).
    /// </summary>
    private async Task SetClockAsync(Guid id, TimeSpan reportedAgo, TimeSpan? respondedAfter)
    {
        var reported = DateTimeOffset.UtcNow - reportedAgo;
        DateTimeOffset? responded = respondedAfter is { } after ? reported + after : null;
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IncidentHubDbContext>();
        Assert.Equal(1, await db.Incidents.Where(x => x.Id == id).ExecuteUpdateAsync(x => x
            .SetProperty(i => i.CreatedAtUtc, reported)
            .SetProperty(i => i.ResponseDueAtUtc, reported.AddMinutes(15))
            .SetProperty(i => i.ResolutionDueAtUtc, reported.AddHours(4))
            .SetProperty(i => i.FirstRespondedAtUtc, responded)));
    }

    private async Task RunJobAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<EscalateIncidents>().RunAsync(batchSize: 100, CancellationToken.None);
    }

    private static async Task<List<EscalationRecordDto>> EscalationsAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<List<EscalationRecordDto>>($"/api/incidents/{id}/escalations", Json))!;

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }
}
