using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.Modules.FlowForge.Api.Contracts;
using ForgeSuite.Modules.FlowForge.Domain;
using ForgeSuite.Modules.FlowForge.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace ForgeSuite.IntegrationTests.FlowForge;

/// <summary>
/// Optimistic concurrency (ADR-004): rowversion on the aggregate roots, ETag on reads, If-Match on writes.
/// Stale If-Match → 412, missing where required → 428, a race caught at SaveChanges → 409.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ConcurrencyTests(ForgeSuiteApiFactory factory, ITestOutputHelper output)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private static readonly object Edit = new { title = "Laptop (32 GB)", description = "Developer laptop, more RAM" };

    // ---------- The ETag contract ----------

    [Fact]
    public async Task Get_ReturnsAStrongETag_InTheHeaderAndTheBody_AndItChangesWithEveryChange()
    {
        var client = factory.CreateClientAs($"etag-{Guid.NewGuid():N}", "Requester");
        var draft = await CreateAsync(client);

        var response = await client.GetAsync($"/api/requests/{draft.Id}");
        var etag = response.Headers.ETag;

        Assert.NotNull(etag);
        Assert.False(etag!.IsWeak);
        Assert.Equal(draft.ETag, etag.Tag);
        var edited = await OkAsync(client.PutAsync($"/api/requests/{draft.Id}", Edit, draft.ETag));
        Assert.NotEqual(draft.ETag, edited.ETag);
    }

    // ---------- Edits: If-Match required ----------

    [Fact]
    public async Task EditingADraft_WithoutIfMatch_Is428()
    {
        var client = factory.CreateClientAs($"no-etag-{Guid.NewGuid():N}", "Requester");
        var draft = await CreateAsync(client);

        await AssertProblemAsync(client.PutAsJsonAsync($"/api/requests/{draft.Id}", Edit),
            HttpStatusCode.PreconditionRequired, "concurrency.if_match_required");
    }

    [Fact]
    public async Task TwoTabsEditingOneDraft_TheSecondSaveIs412_AndTheFirstEditSurvives()
    {
        var client = factory.CreateClientAs($"tabs-{Guid.NewGuid():N}", "Requester");
        var draft = await CreateAsync(client);
        var tab1 = draft.ETag;
        var tab2 = draft.ETag; // both tabs loaded the same version

        await OkAsync(client.PutAsync($"/api/requests/{draft.Id}", new { title = "From tab 1", description = "First save" }, tab1));
        await AssertProblemAsync(client.PutAsync($"/api/requests/{draft.Id}", new { title = "From tab 2", description = "Stale save" }, tab2),
            HttpStatusCode.PreconditionFailed, "concurrency.stale");

        var current = await client.GetFromJsonAsync<RequestResponseDto>($"/api/requests/{draft.Id}", Json);
        Assert.Equal("From tab 1", current!.Title); // no lost update
    }

    [Theory]
    [InlineData("unquoted", HttpStatusCode.OK)]  // people copy the value without quotes; accepted
    [InlineData("star", HttpStatusCode.OK)]      // "*": any version
    [InlineData("list", HttpStatusCode.OK)]      // one of several tags matches
    [InlineData("weak", HttpStatusCode.PreconditionFailed)] // If-Match uses strong comparison
    public async Task IfMatchForms(string form, HttpStatusCode expected)
    {
        var client = factory.CreateClientAs($"forms-{Guid.NewGuid():N}", "Requester");
        var draft = await CreateAsync(client);
        var header = form switch
        {
            "unquoted" => draft.ETag.Trim('"'),
            "star" => "*",
            "list" => $"\"AAAAAAAAAAA=\", {draft.ETag}",
            _ => $"W/{draft.ETag}",
        };

        var response = await client.PutAsync($"/api/requests/{draft.Id}", Edit, header);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task ApprovalFlowAndRuleEdits_NeedIfMatch_AndRefuseAStaleOne()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var key = $"cc-{org.Suffix}";
        var flow = await CreatedAsync<ApprovalFlowDto>(org.Admin.PostAsJsonAsync("/api/approval-flows",
            new { key, name = "Concurrency", steps = new[] { new { name = "Manager approval", kind = "ReportingLine", levelsUp = 1 } } }));
        var body = new { name = "Edited", steps = new[] { new { name = "Skip level", kind = "ReportingLine", levelsUp = 2 } } };

        await AssertProblemAsync(org.Admin.PutAsJsonAsync($"/api/approval-flows/{key}", body), HttpStatusCode.PreconditionRequired, "concurrency.if_match_required");

        // Admin B saves v2; admin A, still looking at v1, must not build v3 on top of it.
        var v2 = await OkAsync<ApprovalFlowDto>(org.Admin.PutAsync($"/api/approval-flows/{key}", body, flow.ETag));
        await AssertProblemAsync(org.Admin.PutAsync($"/api/approval-flows/{key}", body, flow.ETag), HttpStatusCode.PreconditionFailed, "concurrency.stale");
        Assert.Equal(2, v2.Version);

        var rule = await CreatedAsync<ApprovalFlowRuleDto>(org.Admin.PostAsJsonAsync("/api/approval-flow-rules",
            new { name = "Concurrency rule", evaluationOrder = 50_000 + Random.Shared.Next(10_000), flowKey = key, departmentId = org.DepartmentId }));
        var ruleBody = new { name = "Renamed", evaluationOrder = rule.EvaluationOrder, flowKey = key, departmentId = org.DepartmentId };
        await AssertProblemAsync(org.Admin.PutAsJsonAsync($"/api/approval-flow-rules/{rule.Id}", ruleBody), HttpStatusCode.PreconditionRequired, "concurrency.if_match_required");
        var renamed = await OkAsync<ApprovalFlowRuleDto>(org.Admin.PutAsync($"/api/approval-flow-rules/{rule.Id}", ruleBody, rule.ETag));
        await AssertProblemAsync(org.Admin.PutAsync($"/api/approval-flow-rules/{rule.Id}", ruleBody, rule.ETag), HttpStatusCode.PreconditionFailed, "concurrency.stale");
        Assert.Equal("Renamed", renamed.Name);
        await OkAsync<ApprovalFlowRuleDto>(org.Admin.PostAsync($"/api/approval-flow-rules/{rule.Id}/deactivate", renamed.ETag));
    }

    // ---------- Actions: If-Match optional, honoured when sent ----------

    [Fact]
    public async Task Approve_WithAStaleIfMatch_Is412_WithTheCurrentOne_Succeeds()
    {
        var (alice, bob, _, _) = await TwoTeamLeadsAsync();
        var draft = await CreateAsync(alice);
        var submitted = await OkAsync(alice.PostAsync($"/api/requests/{draft.Id}/submit", draft.ETag));

        await AssertProblemAsync(bob.PostAsync($"/api/requests/{draft.Id}/approve", draft.ETag), HttpStatusCode.PreconditionFailed, "concurrency.stale");
        var approved = await OkAsync(bob.PostAsync($"/api/requests/{draft.Id}/approve", submitted.ETag));

        Assert.Equal(RequestStatus.Approved, approved.Status);
    }

    // ---------- Races caught by the rowversion ----------

    [Fact]
    public async Task TwoContextsSavingTheSameRequest_TheSecondThrowsAConcurrencyException()
    {
        var client = factory.CreateClientAs($"contexts-{Guid.NewGuid():N}", "Requester");
        var draft = await CreateAsync(client);
        using var scope1 = factory.Services.CreateScope();
        using var scope2 = factory.Services.CreateScope();
        var db1 = scope1.ServiceProvider.GetRequiredService<FlowForgeDbContext>();
        var db2 = scope2.ServiceProvider.GetRequiredService<FlowForgeDbContext>();
        var details = new RequestDetails(RequestType.GeneralId, null, RequestPriority.Normal);

        var first = await db1.BusinessRequests.SingleAsync(x => x.Id == draft.Id);
        var second = await db2.BusinessRequests.SingleAsync(x => x.Id == draft.Id); // same version as `first`
        first.UpdateDraft(draft.CreatedBy, "First writer", "Saved first", details, TimeProvider.System);
        second.UpdateDraft(draft.CreatedBy, "Second writer", "Saved second", details, TimeProvider.System);

        await db1.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db2.SaveChangesAsync());
    }

    /// <summary>
    /// Bob and Carol share the Team Lead position. Bob approves and Carol rejects at the same moment, 15 times over.
    /// Exactly one wins each time and the stored state is the winner's; the loser is told 409 (a rowversion conflict
    /// when both read Pending, or request.not_pending when the winner had already saved). Never two 200s.
    /// </summary>
    [Fact]
    public async Task ApproveAndRejectAtTheSameMoment_ExactlyOneWins_AndTheStoredStateIsTheWinners()
    {
        var (alice, bob, carol, _) = await TwoTeamLeadsAsync();
        var conflictsCaughtAtSave = 0;

        for (var round = 0; round < 15; round++)
        {
            var draft = await CreateAsync(alice);
            await OkAsync(alice.PostAsync($"/api/requests/{draft.Id}/submit", null));

            var responses = await Task.WhenAll(
                bob.PostAsync($"/api/requests/{draft.Id}/approve", null),
                carol.PostAsJsonAsync($"/api/requests/{draft.Id}/reject", new { comment = "Not this quarter" }));

            var winners = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
            Assert.True(winners == 1, $"round {round}: {winners} winners");
            var loser = responses.Single(r => r.StatusCode != HttpStatusCode.OK);
            Assert.Equal(HttpStatusCode.Conflict, loser.StatusCode);
            var loserCode = await CodeOfAsync(loser);
            Assert.Contains(loserCode, new[] { "concurrency.conflict", "request.not_pending" });
            conflictsCaughtAtSave += loserCode == "concurrency.conflict" ? 1 : 0;

            var expected = responses[0].StatusCode == HttpStatusCode.OK ? RequestStatus.Approved : RequestStatus.Rejected;
            var stored = await alice.GetFromJsonAsync<RequestResponseDto>($"/api/requests/{draft.Id}", Json);
            Assert.Equal(expected, stored!.Status);
            Assert.Equal(expected == RequestStatus.Approved ? ApprovalStepStatus.Approved : ApprovalStepStatus.Rejected, stored.ApprovalSteps[0].Status);
        }

        output.WriteLine($"Rowversion conflicts caught at save: {conflictsCaughtAtSave} of 15 rounds (the rest were serialised by timing).");
    }

    /// <summary>Two admins saving the same flow with the same (valid) ETag at the same moment: one new version, never two.</summary>
    [Fact]
    public async Task TwoAdminsSavingTheSameFlowAtOnce_CreateExactlyOneNewVersion()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var key = $"race-{org.Suffix}";
        var current = await CreatedAsync<ApprovalFlowDto>(org.Admin.PostAsJsonAsync("/api/approval-flows",
            new { key, name = "Race", steps = new[] { new { name = "Manager approval", kind = "ReportingLine", levelsUp = 1 } } }));
        const int rounds = 8;

        for (var round = 0; round < rounds; round++)
        {
            var body = new { name = $"Round {round}", steps = new[] { new { name = "Manager approval", kind = "ReportingLine", levelsUp = 1 } } };
            var responses = await Task.WhenAll(
                org.Admin.PutAsync($"/api/approval-flows/{key}", body, current.ETag),
                org.Admin.PutAsync($"/api/approval-flows/{key}", body, current.ETag));

            Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
            var loser = responses.Single(r => r.StatusCode != HttpStatusCode.OK);
            var code = await CodeOfAsync(loser);
            Assert.True(loser.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed, $"{(int)loser.StatusCode} {code}");
            Assert.Contains(code, new[] { "concurrency.conflict", "conflict.duplicate", "concurrency.stale" });
            output.WriteLine($"round {round}: loser {(int)loser.StatusCode} {code}");

            current = (await responses.Single(r => r.StatusCode == HttpStatusCode.OK).Content.ReadFromJsonAsync<ApprovalFlowDto>(Json))!;
        }

        var versions = await org.Admin.GetFromJsonAsync<List<ApprovalFlowDto>>($"/api/approval-flows/{key}/versions", Json);
        Assert.Equal(Enumerable.Range(1, rounds + 1).Reverse(), versions!.Select(v => v.Version));
        Assert.Single(versions!, v => v.IsCurrent);
    }

    // ---------- Helpers ----------

    /// <summary>Alice (Engineer) and two Team Leads, Bob and Carol, sharing the one position (any holder may decide).</summary>
    private async Task<(HttpClient Alice, HttpClient Bob, HttpClient Carol, TestOrganization Org)> TwoTeamLeadsAsync()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        var bob = org.ClientFor(await org.PersonAsync("bob", org.TeamLead));
        var carol = org.ClientFor(await org.PersonAsync("carol", org.TeamLead));
        return (alice, bob, carol, org);
    }

    private static Task<RequestResponseDto> CreateAsync(HttpClient client) =>
        CreatedAsync<RequestResponseDto>(client.PostAsJsonAsync("/api/requests", new { title = "Laptop", description = "Developer laptop" }));

    private static async Task<T> CreatedAsync<T>(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"→ {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static Task<RequestResponseDto> OkAsync(Task<HttpResponseMessage> call) => OkAsync<RequestResponseDto>(call);

    private static async Task<T> OkAsync<T>(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"→ {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task<string?> CodeOfAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static async Task AssertProblemAsync(Task<HttpResponseMessage> call, HttpStatusCode status, string code)
    {
        var response = await call;
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"expected {(int)status}, got {(int)response.StatusCode}: {body}");
        using var json = JsonDocument.Parse(body);
        Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
    }
}
