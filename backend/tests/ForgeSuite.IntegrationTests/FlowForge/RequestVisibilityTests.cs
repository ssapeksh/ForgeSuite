using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.Modules.Core.Api.Contracts;
using ForgeSuite.Modules.FlowForge.Api.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace ForgeSuite.IntegrationTests.FlowForge;

/// <summary>
/// ADR-013 (closes ISSUE-013, BOLA): a request is visible to its creator, to the current holders of positions its steps
/// are routed to, to whoever decided one of its steps, and to Admins. Everyone else gets 404, through reads and commands.
/// Org: Engineer (alice) → Team Lead (bob) → Manager (carol); dave is a peer Engineer; frank is in another department.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class RequestVisibilityTests(ForgeSuiteApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    [Fact]
    public async Task Creator_AndTheRoutedApprover_SeeIt_APeer_AndSomeoneElsewhere_GetA404Everywhere()
    {
        var (org, alice, bob, _) = await OrgAsync();
        var dave = org.ClientFor(await org.PersonAsync("dave", org.Engineer));
        var frank = org.ClientFor(await org.PersonAsync("frank", await org.AddPositionAsync("Analyst", 10, departmentId: await org.AddDepartmentAsync("Finance", underThisDepartment: false))));
        var request = await SubmittedAsync(alice);

        await AssertVisibleAsync(alice, request.Id);
        await AssertVisibleAsync(bob, request.Id);
        foreach (var outsider in new[] { dave, frank })
        {
            await AssertHiddenAsync(outsider, request.Id);
            await AssertProblemAsync(outsider.PostAsync($"/api/requests/{request.Id}/approve", null), HttpStatusCode.NotFound, "request.not_found");
            await AssertProblemAsync(outsider.PostAsJsonAsync($"/api/requests/{request.Id}/reject", new { comment = "No" }), HttpStatusCode.NotFound, "request.not_found");
        }
    }

    [Fact]
    public async Task AHiddenRequest_LooksExactlyLikeOneThatDoesntExist()
    {
        var (org, alice, _, _) = await OrgAsync();
        var dave = org.ClientFor(await org.PersonAsync("dave", org.Engineer));
        var request = await SubmittedAsync(alice);

        var hidden = await dave.GetAsync($"/api/requests/{request.Id}");
        var missing = await dave.GetAsync($"/api/requests/{Guid.NewGuid()}");

        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (hidden.StatusCode, missing.StatusCode));
        Assert.Equal(Shape(await hidden.Content.ReadAsStringAsync()), Shape(await missing.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task ADraft_IsVisibleOnlyToItsCreator_EvenToTheFutureApprover()
    {
        var (_, alice, bob, _) = await OrgAsync();
        var draft = await CreateAsync(alice);

        await AssertVisibleAsync(alice, draft.Id);
        await AssertHiddenAsync(bob, draft.Id);
        await AssertProblemAsync(bob.PostAsync($"/api/requests/{draft.Id}/submit", null), HttpStatusCode.NotFound, "request.not_found");
    }

    [Fact]
    public async Task AWaitingLaterStep_AlreadyShowsTheRequestToThatStepsHolder()
    {
        var (org, alice, _, carol) = await OrgAsync();
        // Two steps: Team Lead, then Manager. Carol's step is Waiting until bob approves, but she can already see it.
        var flowKey = $"two-step-{org.Suffix}";
        await PostOkAsync(org.Admin, "/api/approval-flows", new
        {
            key = flowKey, name = "Two step",
            steps = new object[] { new { name = "Lead", kind = "ReportingLine", levelsUp = 1 }, new { name = "Manager", kind = "ReportingLine", levelsUp = 2 } },
        });
        await PostOkAsync(org.Admin, "/api/approval-flow-rules",
            new { name = $"Two step for {org.Suffix}", evaluationOrder = 5000 + Random.Shared.Next(100_000), flowKey, departmentId = org.DepartmentId });

        var request = await SubmittedAsync(alice);

        Assert.Equal(2, request.ApprovalSteps.Count);
        await AssertVisibleAsync(carol, request.Id);
    }

    [Fact]
    public async Task ASuccessorInThePosition_SeesItsRequests_TheDecider_StillSeesWhatTheyDecided_AfterMoving()
    {
        var (org, alice, bob, _) = await OrgAsync();
        var request = await SubmittedAsync(alice);
        await OkAsync<RequestResponseDto>(bob.PostAsync($"/api/requests/{request.Id}/approve", null));

        // Bob moves to another job: his Team Lead assignment ends; erin takes over the desk.
        var otherDesk = await org.AddPositionAsync("Architect", 25);
        var bobId = (await OkAsync<MeDto>(bob.GetAsync("/api/users/me"))).Id;
        await PostOkAsync(org.Admin, "/api/org/assignments", new { userId = bobId, positionId = otherDesk });
        var leadAssignment = (await OkAsync<List<AssignmentDto>>(org.Admin.GetAsync($"/api/org/assignments?positionId={org.TeamLead}"))).Single(a => a.UserId == bobId);
        var newPrimary = (await OkAsync<List<AssignmentDto>>(org.Admin.GetAsync($"/api/org/assignments?positionId={otherDesk}"))).Single().Id;
        await PostOkAsync(org.Admin, $"/api/org/assignments/{leadAssignment.Id}/end", new { newPrimaryAssignmentId = newPrimary });
        var erin = org.ClientFor(await org.PersonAsync("erin", org.TeamLead));

        await AssertVisibleAsync(bob, request.Id);   // rule 3: he decided step 1
        await AssertVisibleAsync(erin, request.Id);  // rule 2: the step is routed to the desk she now holds
    }

    [Fact]
    public async Task Admin_SeesEveryRequest_IncludingDrafts()
    {
        var (org, alice, _, _) = await OrgAsync();
        var draft = await CreateAsync(alice);

        await AssertVisibleAsync(org.Admin, draft.Id);
    }

    [Fact]
    public async Task TheList_CountsAndPagesOnlyVisibleRequests_AndCreatedByMeNarrowsItToYourOwn()
    {
        var (org, alice, bob, _) = await OrgAsync();
        var mine = await SubmittedAsync(alice);
        var bobsOwn = await CreateAsync(bob);
        var dave = org.ClientFor(await org.PersonAsync("dave", org.Engineer));
        var davesOwn = await CreateAsync(dave);

        var bobSees = await ListAsync(bob, "/api/requests?pageSize=100");
        Assert.Contains(bobSees.Items, r => r.Id == mine.Id);       // routed to him
        Assert.Contains(bobSees.Items, r => r.Id == bobsOwn.Id);    // his own
        Assert.DoesNotContain(bobSees.Items, r => r.Id == davesOwn.Id);
        Assert.Equal(bobSees.Items.Count, bobSees.TotalCount);      // the count never includes hidden requests

        var bobsMine = await ListAsync(bob, "/api/requests?createdByMe=true&pageSize=100");
        Assert.Equal([bobsOwn.Id], bobsMine.Items.Select(r => r.Id));

        var page1 = await ListAsync(alice, "/api/requests?pageSize=1");
        Assert.Equal((1, 1), (page1.Items.Count, page1.TotalCount)); // alice sees one request: hers
    }

    [Fact]
    public async Task History_HasTheSameVisibilityAsTheRequest()
    {
        var (org, alice, bob, _) = await OrgAsync();
        var dave = org.ClientFor(await org.PersonAsync("dave", org.Engineer));
        var request = await SubmittedAsync(alice);

        Assert.Equal(HttpStatusCode.OK, (await bob.GetAsync($"/api/requests/{request.Id}/history")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await dave.GetAsync($"/api/requests/{request.Id}/history")).StatusCode);
    }

    // ---------- Helpers ----------

    private async Task<(TestOrganization Org, HttpClient Alice, HttpClient Bob, HttpClient Carol)> OrgAsync()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        var bob = org.ClientFor(await org.PersonAsync("bob", org.TeamLead));
        var carol = org.ClientFor(await org.PersonAsync("carol", org.Manager));
        return (org, alice, bob, carol);
    }

    private static async Task<RequestResponseDto> CreateAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/requests", new { title = "Monitor", description = "27-inch monitor" });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<RequestResponseDto>(Json))!;
    }

    private static async Task<RequestResponseDto> SubmittedAsync(HttpClient creator) =>
        await OkAsync<RequestResponseDto>(creator.PostAsync($"/api/requests/{(await CreateAsync(creator)).Id}/submit", null));

    private static async Task AssertVisibleAsync(HttpClient client, Guid id)
    {
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/requests/{id}")).StatusCode);
        Assert.Contains((await ListAsync(client, "/api/requests?pageSize=100")).Items, r => r.Id == id);
    }

    private static async Task AssertHiddenAsync(HttpClient client, Guid id)
    {
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/requests/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/requests/{id}/history")).StatusCode);
        Assert.DoesNotContain((await ListAsync(client, "/api/requests?pageSize=100")).Items, r => r.Id == id);
    }

    private static async Task<PagedResult<RequestResponseDto>> ListAsync(HttpClient client, string url) =>
        await OkAsync<PagedResult<RequestResponseDto>>(client.GetAsync(url));

    private static async Task<T> OkAsync<T>(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"→ {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task PostOkAsync(HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body);
        Assert.True(response.IsSuccessStatusCode, $"{url} → {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    private static async Task AssertProblemAsync(Task<HttpResponseMessage> call, HttpStatusCode status, string code)
    {
        var response = await call;
        Assert.True(response.StatusCode == status, $"expected {(int)status}, got {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<ProblemDetails>(Json))!.Extensions["code"]?.ToString());
    }

    /// <summary>The body's property names, without values (the trace id differs per request).</summary>
    private static string Shape(string json) =>
        string.Join(",", JsonDocument.Parse(json).RootElement.EnumerateObject().Select(p => p.Name).Order());
}
