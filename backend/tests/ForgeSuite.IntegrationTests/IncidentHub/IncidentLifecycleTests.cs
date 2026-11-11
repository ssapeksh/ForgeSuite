using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.Core;
using ForgeSuite.Modules.IncidentHub.Api.Contracts;
using ForgeSuite.Modules.IncidentHub.Domain;

namespace ForgeSuite.IntegrationTests.IncidentHub;

/// <summary>Phase 3 · P3-1b (ADR-017): the lifecycle commands, If-Match, who may act, comments and the histories.</summary>
[Collection(ApiCollection.Name)]
public sealed class IncidentLifecycleTests(ForgeSuiteApiFactory factory) : IAsyncLifetime
{
    // The demo support team (DemoOrganizationSeeder): their Keycloak ids are their token subjects.
    private const string HeidiSubject = "de000000-0000-4000-8000-000000000009";
    private const string IvanSubject = "de000000-0000-4000-8000-000000000010";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private HttpClient _heidi = null!;
    private HttpClient _ivan = null!;
    private Guid _heidiId;
    private Guid _ivanId;

    public async Task InitializeAsync()
    {
        await factory.Services.SeedDemoOrganizationAsync(); // IT-SUP with Heidi and Ivan (idempotent)
        _heidi = factory.CreateClientAs(HeidiSubject, Roles.Requester, Roles.SupportAgent);
        _ivan = factory.CreateClientAs(IvanSubject, Roles.Requester, Roles.SupportAgent);
        var team = await _heidi.GetFromJsonAsync<List<AssigneeDto>>("/api/incidents/assignees", Json);
        _heidiId = team!.Single(m => m.DisplayName.StartsWith("Heidi")).UserId;
        _ivanId = team!.Single(m => m.DisplayName.StartsWith("Ivan")).UserId;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private HttpClient NewReporter() => factory.CreateClientAs($"lifecycle-reporter-{Guid.NewGuid():N}", Roles.Requester);

    [Fact]
    public async Task TheWholeLifecycle_RecordsEveryStep()
    {
        var reporter = NewReporter();
        var incident = await ReportAsync(reporter);

        incident = await OkAsync(_heidi, incident, "assign", new { assigneeId = _heidiId });
        Assert.Equal((IncidentStatus.Assigned, (Guid?)_heidiId), (incident.Status, incident.AssigneeId));
        Assert.NotNull(incident.FirstRespondedAtUtc); // response met by the first assignment
        incident = await OkAsync(_heidi, incident, "start");
        incident = await OkAsync(_heidi, incident, "resolve", new { note = "Restarted the payment gateway." });
        Assert.NotNull(incident.ResolvedAtUtc);
        incident = await OkAsync(reporter, incident, "reopen", new { note = "Payments fail again." });
        Assert.Null(incident.ResolvedAtUtc);
        incident = await OkAsync(_heidi, incident, "resolve", new { note = "Replaced the expired certificate." });
        incident = await OkAsync(reporter, incident, "close");
        Assert.Equal(IncidentStatus.Closed, incident.Status);
        Assert.NotNull(incident.ClosedAtUtc);

        var history = await reporter.GetFromJsonAsync<List<IncidentStatusChangeDto>>($"/api/incidents/{incident.Id}/history", Json);
        Assert.Equal(
            [IncidentStatus.New, IncidentStatus.Assigned, IncidentStatus.InProgress, IncidentStatus.Resolved, IncidentStatus.InProgress,
             IncidentStatus.Resolved, IncidentStatus.Closed],
            history!.Select(h => h.ToStatus));
        Assert.Equal("Payments fail again.", history![4].Note);
        var assignments = await reporter.GetFromJsonAsync<List<IncidentAssignmentChangeDto>>($"/api/incidents/{incident.Id}/assignments", Json);
        Assert.Equal(((Guid?)null, _heidiId), (Assert.Single(assignments!).PreviousAssigneeId, assignments![0].NewAssigneeId));
    }

    [Fact]
    public async Task Commands_NeedIfMatch_AndRefuseAStaleOne()
    {
        var incident = await ReportAsync(NewReporter());

        Assert.Equal((HttpStatusCode)428, (await PostAsync(_heidi, incident.Id, "assign", ifMatch: null, new { assigneeId = _heidiId })).StatusCode);
        var assigned = await OkAsync(_heidi, incident, "assign", new { assigneeId = _heidiId });
        await AssertProblemAsync(await PostAsync(_ivan, incident.Id, "assign", incident.ETag, new { assigneeId = _ivanId }),
            HttpStatusCode.PreconditionFailed, "concurrency.stale");
        Assert.NotEqual(incident.ETag, assigned.ETag);
    }

    [Fact]
    public async Task TwoAgentsGrabbingTheSameIncident_OnlyOneWins()
    {
        var incident = await ReportAsync(NewReporter());

        var responses = await Task.WhenAll(
            PostAsync(_heidi, incident.Id, "assign", incident.ETag, new { assigneeId = _heidiId }),
            PostAsync(_ivan, incident.Id, "assign", incident.ETag, new { assigneeId = _ivanId }));

        // The loser either saw the new version already (412) or lost at SaveChanges on the row version (409, ADR-004).
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, r => r.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict);
        var assignments = await _heidi.GetFromJsonAsync<List<IncidentAssignmentChangeDto>>($"/api/incidents/{incident.Id}/assignments", Json);
        Assert.Single(assignments!);
    }

    [Fact]
    public async Task WhoMayAct_IsChecked()
    {
        var reporter = NewReporter();
        var incident = await ReportAsync(reporter);

        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(reporter, incident.Id, "assign", incident.ETag, new { assigneeId = _heidiId })).StatusCode);
        await AssertProblemAsync(await PostAsync(_heidi, incident.Id, "assign", incident.ETag, new { assigneeId = Guid.NewGuid() }),
            HttpStatusCode.BadRequest, "incident.assignee_not_in_team");

        incident = await OkAsync(_heidi, incident, "assign", new { assigneeId = _heidiId });
        await AssertProblemAsync(await PostAsync(_ivan, incident.Id, "start", incident.ETag), HttpStatusCode.Forbidden, "incident.not_assignee");
        await AssertProblemAsync(await PostAsync(_heidi, incident.Id, "close", incident.ETag), HttpStatusCode.Conflict, "incident.invalid_transition");
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(NewReporter(), incident.Id, "reopen", incident.ETag, new { note = "x" })).StatusCode);
    }

    [Fact]
    public async Task NotesAreRequired_WhereTheTableSaysSo()
    {
        var incident = await ReportAsync(NewReporter());
        incident = await OkAsync(_heidi, incident, "assign", new { assigneeId = _heidiId });
        incident = await OkAsync(_heidi, incident, "start");

        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(_heidi, incident.Id, "resolve", incident.ETag, new { note = "" })).StatusCode);
    }

    [Fact]
    public async Task Triage_RecalculatesTheDeadlines_FromTheReportTime()
    {
        var incident = await ReportAsync(NewReporter(), categoryId: 1, priority: "P3Medium"); // 4 h / 3 days

        var triaged = await OkAsync(_heidi, incident, "triage", new { priority = "P2High", categoryId = IncidentCategory.SecurityId, note = "Phishing." });

        Assert.Equal((IncidentPriority.P2High, "Security", (int?)5), (triaged.Priority, triaged.CategoryName, triaged.SlaPolicyId));
        Assert.Equal(incident.CreatedAtUtc.AddMinutes(15), triaged.ResponseDueAtUtc);
        Assert.Equal(incident.CreatedAtUtc.AddHours(4), triaged.ResolutionDueAtUtc);
    }

    [Fact]
    public async Task Comments_ForEveryoneWhoCanSee_AppendOnly_AndNotOnceClosed()
    {
        var reporter = NewReporter();
        var incident = await ReportAsync(reporter);

        Assert.Equal(HttpStatusCode.Created, (await reporter.PostAsJsonAsync($"/api/incidents/{incident.Id}/comments", new { body = "Started at 09:40." })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await _heidi.PostAsJsonAsync($"/api/incidents/{incident.Id}/comments", new { body = "Looking." })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await NewReporter().PostAsJsonAsync($"/api/incidents/{incident.Id}/comments", new { body = "Hi" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await reporter.PostAsJsonAsync($"/api/incidents/{incident.Id}/comments", new { body = "" })).StatusCode);

        var comments = await reporter.GetFromJsonAsync<List<IncidentCommentDto>>($"/api/incidents/{incident.Id}/comments", Json);
        Assert.Equal(["Started at 09:40.", "Looking."], comments!.Select(c => c.Body));
        var unchanged = await reporter.GetFromJsonAsync<IncidentDto>($"/api/incidents/{incident.Id}", Json);
        Assert.Equal(incident.ETag, unchanged!.ETag); // a comment doesn't change the incident's version

        incident = await OkAsync(_heidi, incident, "assign", new { assigneeId = _heidiId });
        incident = await OkAsync(_heidi, incident, "start");
        incident = await OkAsync(_heidi, incident, "resolve", new { note = "Fixed." });
        await OkAsync(reporter, incident, "close");
        await AssertProblemAsync(await reporter.PostAsJsonAsync($"/api/incidents/{incident.Id}/comments", new { body = "Late" }),
            HttpStatusCode.Conflict, "incident.closed");
    }

    [Fact]
    public async Task People_AreShownByName_NotJustById() // P3-3 decision 1a
    {
        var subject = $"lifecycle-named-{Guid.NewGuid():N}"; // the test host pre-provisions users with their subject as the name
        var reporter = factory.CreateClientAs(subject, Roles.Requester);
        var incident = await ReportAsync(reporter);
        incident = await OkAsync(_heidi, incident, "assign", new { assigneeId = _heidiId });
        await reporter.PostAsJsonAsync($"/api/incidents/{incident.Id}/comments", new { body = "Thanks!" });

        var read = await reporter.GetFromJsonAsync<IncidentDto>($"/api/incidents/{incident.Id}", Json);
        Assert.Equal((subject, "Heidi (Support Engineer)"), (read!.ReportedByName, read.AssigneeName));

        var history = await reporter.GetFromJsonAsync<List<IncidentStatusChangeDto>>($"/api/incidents/{incident.Id}/history", Json);
        Assert.Equal([subject, "Heidi (Support Engineer)"], history!.Select(h => h.ActorName));
        var comment = Assert.Single((await reporter.GetFromJsonAsync<List<IncidentCommentDto>>($"/api/incidents/{incident.Id}/comments", Json))!);
        Assert.Equal(subject, comment.AuthorName);
        var assignment = Assert.Single((await reporter.GetFromJsonAsync<List<IncidentAssignmentChangeDto>>($"/api/incidents/{incident.Id}/assignments", Json))!);
        Assert.Equal(((string?)null, "Heidi (Support Engineer)", "Heidi (Support Engineer)"),
            (assignment.PreviousAssigneeName, assignment.NewAssigneeName, assignment.ActorName));
        var mine = await reporter.GetFromJsonAsync<ForgeSuite.BuildingBlocks.Pagination.PagedResult<IncidentDto>>("/api/incidents?reportedByMe=true", Json);
        Assert.Equal("Heidi (Support Engineer)", Assert.Single(mine!.Items).AssigneeName);
    }

    [Fact]
    public async Task TheOpenFilter_LeavesOutResolvedAndClosed_AndCombinesWithTheOthers() // P6-3 decision 3a
    {
        var reporter = NewReporter();
        var fresh = await ReportAsync(reporter);
        var assigned = await OkAsync(_heidi, await ReportAsync(reporter), "assign", new { assigneeId = _heidiId });
        var working = await OkAsync(_heidi, assigned, "start"); // InProgress; a new one stays Assigned below
        assigned = await OkAsync(_heidi, await ReportAsync(reporter), "assign", new { assigneeId = _heidiId });
        var resolved = await OkAsync(_heidi, await OkAsync(_heidi,
            await OkAsync(_heidi, await ReportAsync(reporter), "assign", new { assigneeId = _heidiId }), "start"), "resolve", new { note = "Fixed." });
        var closed = await OkAsync(reporter, await OkAsync(_heidi, await OkAsync(_heidi,
            await OkAsync(_heidi, await ReportAsync(reporter), "assign", new { assigneeId = _heidiId }), "start"), "resolve", new { note = "Done." }), "close");
        var someoneElses = await ReportAsync(NewReporter());

        var open = await ListAsync(reporter, "reportedByMe=true&open=true");
        Assert.Equal(new[] { fresh.Id, assigned.Id, working.Id }.Order(), open.Items.Select(i => i.Id).Order());
        Assert.Equal(3, open.TotalCount);
        Assert.Equal(new[] { fresh.Id, assigned.Id, working.Id, resolved.Id, closed.Id }.Order(),
            (await ListAsync(reporter, "reportedByMe=true")).Items.Select(i => i.Id).Order());

        // Support sees everyone's incidents; open still leaves out the finished ones, and combines with unassigned.
        var support = await ListAsync(_heidi, "open=true&pageSize=100");
        Assert.All(support.Items, i => Assert.True(i.Status is not (IncidentStatus.Resolved or IncidentStatus.Closed), $"{i.Number}: {i.Status}"));
        Assert.DoesNotContain(resolved.Id, support.Items.Select(i => i.Id));
        var unassigned = await ListAsync(_heidi, "open=true&unassigned=true&pageSize=100");
        Assert.Contains(someoneElses.Id, unassigned.Items.Select(i => i.Id));
        Assert.DoesNotContain(assigned.Id, unassigned.Items.Select(i => i.Id));
    }

    // ---------- helpers ----------

    private static async Task<ForgeSuite.BuildingBlocks.Pagination.PagedResult<IncidentDto>> ListAsync(HttpClient client, string query) =>
        (await client.GetFromJsonAsync<ForgeSuite.BuildingBlocks.Pagination.PagedResult<IncidentDto>>($"/api/incidents?{query}", Json))!;

    private static async Task<IncidentDto> ReportAsync(HttpClient client, int categoryId = 1, string priority = "P1Critical")
    {
        var response = await client.PostAsJsonAsync("/api/incidents",
            new { title = "Checkout is down", description = "502 on every payment.", categoryId, priority });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<IncidentDto>(Json))!;
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, Guid id, string action, string? ifMatch, object? body = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/incidents/{id}/{action}")
        {
            Content = body is null ? null : JsonContent.Create(body),
        };
        if (ifMatch is not null)
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        return client.SendAsync(request);
    }

    /// <summary>Runs one command with the incident's current ETag and returns the incident after it (200).</summary>
    private static async Task<IncidentDto> OkAsync(HttpClient client, IncidentDto incident, string action, object? body = null)
    {
        var response = await PostAsync(client, incident.Id, action, incident.ETag, body);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{action}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        var after = (await response.Content.ReadFromJsonAsync<IncidentDto>(Json))!;
        Assert.Equal(after.ETag, response.Headers.ETag?.Tag);
        return after;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }
}
