using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.Modules.Core;
using ForgeSuite.Modules.IncidentHub.Api.Contracts;
using ForgeSuite.Modules.IncidentHub.Domain;
using ForgeSuite.Modules.IncidentHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.IntegrationTests.IncidentHub;

/// <summary>Phase 3 · P3-1a (ADR-017): reporting incidents, SLA snapshots, numbers, visibility and the support team.</summary>
[Collection(ApiCollection.Name)]
public sealed class IncidentTests(ForgeSuiteApiFactory factory)
{
    private const int App = 1, Security = IncidentCategory.SecurityId;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _agent = factory.CreateClientAs("incident-agent", Roles.Requester, Roles.SupportAgent);
    private readonly HttpClient _admin = factory.CreateClientAs("incident-admin", Roles.Admin);

    /// <summary>A reporter of its own, so "reportedByMe" lists only this test's incidents.</summary>
    private HttpClient NewReporter() => factory.CreateClientAs($"incident-reporter-{Guid.NewGuid():N}", Roles.Requester);

    private static object NewIncident(string title = "Checkout is down", int categoryId = App, string? priority = "P1Critical") =>
        new { title, description = "Every payment fails with 502.", categoryId, priority };

    [Fact]
    public async Task Report_SetsTheDeadlinesFromThePolicy_ANumber_AndAnETag()
    {
        var before = DateTimeOffset.UtcNow;

        var response = await NewReporter().PostAsJsonAsync("/api/incidents", NewIncident());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var incident = (await response.Content.ReadFromJsonAsync<IncidentDto>(Json))!;
        Assert.Matches(@"^INC-\d{4,}$", incident.Number);
        Assert.Equal((IncidentStatus.New, IncidentPriority.P1Critical, "Application", (int?)1),
            (incident.Status, incident.Priority, incident.CategoryName, incident.SlaPolicyId));
        Assert.InRange(incident.CreatedAtUtc, before, DateTimeOffset.UtcNow);
        Assert.Equal(incident.CreatedAtUtc.AddMinutes(15), incident.ResponseDueAtUtc); // P1: 15 min / 4 h
        Assert.Equal(incident.CreatedAtUtc.AddHours(4), incident.ResolutionDueAtUtc);
        Assert.False(incident.IsOverdue);
        Assert.Equal(incident.ETag, response.Headers.ETag?.Tag);
        Assert.Equal($"/api/incidents/{incident.Id}", response.Headers.Location!.AbsolutePath);
    }

    [Theory]
    [InlineData(Security, "P2High", 5, 15)] // the Security override
    [InlineData(App, "P2High", 2, 30)]      // the P2 default
    [InlineData(App, null, 3, 240)]         // no priority given: P3Medium
    public async Task ThePolicy_IsTheCategorysOverride_ElseThePrioritysDefault(int categoryId, string? priority, int policyId, int responseMinutes)
    {
        var incident = await ReportAsync(NewReporter(), NewIncident(categoryId: categoryId, priority: priority));

        Assert.Equal(policyId, incident.SlaPolicyId);
        Assert.Equal(incident.CreatedAtUtc.AddMinutes(responseMinutes), incident.ResponseDueAtUtc);
    }

    [Fact]
    public async Task BadInput_Is400()
    {
        var reporter = NewReporter();

        await AssertProblemAsync(await reporter.PostAsJsonAsync("/api/incidents", NewIncident(categoryId: 99)),
            HttpStatusCode.BadRequest, "incident.category_unknown");
        Assert.Equal(HttpStatusCode.BadRequest, (await reporter.PostAsJsonAsync("/api/incidents", NewIncident(title: "ab"))).StatusCode);
    }

    [Fact]
    public async Task OnlyTheReporter_SupportAndAdmins_SeeAnIncident_EveryoneElseGets404()
    {
        var reporter = NewReporter();
        var stranger = NewReporter();
        var incident = await ReportAsync(reporter, NewIncident());

        foreach (var client in new[] { reporter, _agent, _admin })
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/incidents/{incident.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/incidents/{incident.Id}/history")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/incidents/{incident.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/incidents/{incident.Id}/history")).StatusCode);
        Assert.DoesNotContain((await ListAsync(stranger, "")).Items, i => i.Id == incident.Id); // not listed, not counted
        Assert.Contains((await ListAsync(_agent, "pageSize=100")).Items, i => i.Id == incident.Id);
    }

    [Fact]
    public async Task TheHistory_StartsWithTheReport()
    {
        var reporter = NewReporter();
        var incident = await ReportAsync(reporter, NewIncident());

        var history = await reporter.GetFromJsonAsync<List<IncidentStatusChangeDto>>($"/api/incidents/{incident.Id}/history", Json);

        var created = Assert.Single(history!);
        Assert.Equal(((IncidentStatus?)null, IncidentStatus.New, incident.ReportedBy, "Reported"),
            (created.FromStatus, created.ToStatus, created.ActorId, created.Note));
    }

    [Fact]
    public async Task ThirtyParallelReports_GetThirtyDifferentNumbers()
    {
        var reporter = NewReporter();

        var incidents = await Task.WhenAll(Enumerable.Range(0, 30).Select(i => ReportAsync(reporter, NewIncident($"Parallel {i}"))));

        Assert.Equal(30, incidents.Select(i => i.Number).Distinct().Count()); // a SEQUENCE never hands out a number twice
        Assert.All(incidents, i => Assert.True(long.Parse(i.Number["INC-".Length..]) >= 1001));
    }

    [Fact]
    public async Task Filters_Combine_AndOverdueMeansOpenAndPastADeadline()
    {
        var reporter = NewReporter();
        var onTime = await ReportAsync(reporter, NewIncident("On time"));
        var late = await ReportAsync(reporter, NewIncident("Late"));
        var low = await ReportAsync(reporter, NewIncident("Low", priority: "P4Low"));
        await MoveDeadlinesIntoThePastAsync(late.Id);

        var mine = await ListAsync(reporter, "reportedByMe=true");
        Assert.Equal([low.Id, late.Id, onTime.Id], mine.Items.Select(i => i.Id)); // newest first
        Assert.Equal([late.Id], (await ListAsync(reporter, "reportedByMe=true&overdue=true")).Items.Select(i => i.Id));
        Assert.True((await reporter.GetFromJsonAsync<IncidentDto>($"/api/incidents/{late.Id}", Json))!.IsOverdue);
        Assert.Equal([low.Id], (await ListAsync(reporter, "reportedByMe=true&priority=P4Low")).Items.Select(i => i.Id));
        Assert.Equal(3, (await ListAsync(reporter, "reportedByMe=true&status=New&unassigned=true")).TotalCount);
        Assert.Empty((await ListAsync(reporter, "reportedByMe=true&assignedToMe=true")).Items);
        Assert.Equal(HttpStatusCode.BadRequest, (await reporter.GetAsync("/api/incidents?pageSize=101")).StatusCode);
    }

    [Fact]
    public async Task TheSupportTeam_IsTheSupportDepartmentsMembers_AndOnlySupportMayAsk()
    {
        await factory.Services.SeedDemoOrganizationAsync(); // IT-SUP: Ivan (Support Lead), Heidi (Support Engineer)

        var team = await _agent.GetFromJsonAsync<List<AssigneeDto>>("/api/incidents/assignees", Json);

        Assert.Equal(["Heidi (Support Engineer)", "Ivan (Support Lead)"], team!.Select(m => m.DisplayName));
        Assert.Equal(["Support Engineer"], team![0].PositionTitles);
        Assert.Equal(HttpStatusCode.Forbidden, (await NewReporter().GetAsync("/api/incidents/assignees")).StatusCode);
    }

    [Fact]
    public async Task ReferenceData_ComesFromTheMigration()
    {
        var reader = NewReporter();

        var categories = await reader.GetFromJsonAsync<List<IncidentCategoryDto>>("/api/incident-categories", Json);
        var policies = await reader.GetFromJsonAsync<List<SlaPolicyDto>>("/api/sla-policies", Json);
        var levels = await reader.GetFromJsonAsync<List<EscalationLevelDto>>("/api/escalation-levels", Json);

        Assert.Equal(["Application", "Infrastructure", "Inventory", "Security"], categories!.Select(c => c.Name));
        Assert.Equal(5, policies!.Count);
        Assert.Equal([(1, 80), (2, 100), (3, 150)], levels!.Select(l => (l.Stage, l.TriggerPercent)));
    }

    [Fact]
    public async Task TheDatabase_RefusesHalfAnSla() // CK_Incidents_Deadlines: both deadlines or neither
    {
        var incident = await ReportAsync(NewReporter(), NewIncident());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IncidentHubDbContext>();

        // Without the explicit IS NOT NULL in the CHECK, "NULL >= response" is UNKNOWN, and a CHECK lets UNKNOWN through.
        var error = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => db.Incidents.Where(x => x.Id == incident.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(i => i.ResolutionDueAtUtc, (DateTimeOffset?)null)));
        Assert.Contains("CK_Incidents_Deadlines", error.Message);
    }

    // ---------- helpers ----------

    private static async Task<IncidentDto> ReportAsync(HttpClient client, object body)
    {
        var response = await client.PostAsJsonAsync("/api/incidents", body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<IncidentDto>(Json))!;
    }

    private static async Task<PagedResult<IncidentDto>> ListAsync(HttpClient client, string query) =>
        (await client.GetFromJsonAsync<PagedResult<IncidentDto>>($"/api/incidents?{query}", Json))!;

    private async Task MoveDeadlinesIntoThePastAsync(Guid id)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IncidentHubDbContext>();
        var now = DateTimeOffset.UtcNow;
        Assert.Equal(1, await db.Incidents.Where(x => x.Id == id).ExecuteUpdateAsync(x => x
            .SetProperty(i => i.ResponseDueAtUtc, now.AddHours(-2))
            .SetProperty(i => i.ResolutionDueAtUtc, now.AddHours(-1))));
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }
}
