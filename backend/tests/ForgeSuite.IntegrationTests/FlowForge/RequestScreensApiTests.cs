using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.Modules.FlowForge.Api.Contracts;
using ForgeSuite.Modules.FlowForge.Domain;

namespace ForgeSuite.IntegrationTests.FlowForge;

/// <summary>
/// Phase 6 · P6-1: what the request screens need from the API. A status filter on the list (decision 2a), and names
/// beside the ids: the creator, each step's approver position and decider, and each history entry's actor (3a).
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class RequestScreensApiTests(ForgeSuiteApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    [Fact]
    public async Task TheList_FiltersByStatus_TogetherWithMine_AndRefusesAnUnknownStatus()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        org.ClientFor(await org.PersonAsync("bob", org.TeamLead));
        var draft = await CreateAsync(alice, "Still a draft");
        var submitted = await CreateAsync(alice, "Sent for approval");
        await OkAsync(alice.PostAsync($"/api/requests/{submitted.Id}/submit", null));

        Assert.Equal([draft.Id], await IdsAsync(alice, "?createdByMe=true&status=Draft"));
        Assert.Equal([submitted.Id], await IdsAsync(alice, "?createdByMe=true&status=PendingApproval"));
        Assert.Empty(await IdsAsync(alice, "?createdByMe=true&status=Approved"));
        Assert.Equal(2, (await IdsAsync(alice, "?createdByMe=true")).Count);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.GetAsync("/api/requests?status=Lost")).StatusCode);
    }

    [Fact]
    public async Task Requests_TheirSteps_AndTheirHistory_CarryNames_NotJustIds()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var aliceSubject = await org.PersonAsync("alice", org.Engineer);
        var bobSubject = await org.PersonAsync("bob", org.TeamLead);
        var (alice, bob) = (org.ClientFor(aliceSubject), org.ClientFor(bobSubject));
        var request = await CreateAsync(alice, "Laptop");
        await OkAsync(alice.PostAsync($"/api/requests/{request.Id}/submit", null));

        // Waiting for Bob: the step names the position, and nobody has decided yet.
        var waiting = Assert.Single((await bob.GetFromJsonAsync<PagedResult<RequestResponseDto>>("/api/requests/awaiting-my-approval", Json))!.Items);
        Assert.Equal((aliceSubject, "Team Lead", (string?)null), (waiting.CreatedByName, waiting.ApprovalSteps[0].ApproverPositionTitle, waiting.ApprovalSteps[0].DecidedByName));

        var approved = await OkAsync(bob.PostAsync($"/api/requests/{request.Id}/approve", null)); // a command's answer is named too
        Assert.Equal(bobSubject, approved.ApprovalSteps[0].DecidedByName);

        var read = (await alice.GetFromJsonAsync<RequestResponseDto>($"/api/requests/{request.Id}", Json))!;
        Assert.Equal((aliceSubject, "Team Lead", bobSubject), (read.CreatedByName, read.ApprovalSteps[0].ApproverPositionTitle, read.ApprovalSteps[0].DecidedByName));
        Assert.Equal(aliceSubject, Assert.Single((await alice.GetFromJsonAsync<PagedResult<RequestResponseDto>>("/api/requests?createdByMe=true", Json))!.Items).CreatedByName);

        var history = (await alice.GetFromJsonAsync<List<RequestHistoryEntryDto>>($"/api/requests/{request.Id}/history", Json))!;
        Assert.Equal([aliceSubject, aliceSubject, bobSubject], history.Select(h => h.ActorName));
    }

    [Fact]
    public async Task TheRequestTypes_TellTheFormWhichNeedStock() // P6-2 decision 1a
    {
        var anyone = factory.CreateClientAs($"types-{Guid.NewGuid():N}", Roles.Requester);

        var types = (await anyone.GetFromJsonAsync<List<RequestTypeDto>>("/api/request-types", Json))!;

        Assert.Equal(
            [("GENERAL", false), ("PURCHASE", false), ("STOCK", true), ("ACCESS", false)],
            types.Select(t => (t.Code, t.RequiresStock)));
        Assert.All(types, t => Assert.False(string.IsNullOrWhiteSpace(t.Name)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/api/request-types")).StatusCode);
    }

    private static async Task<IReadOnlyList<Guid>> IdsAsync(HttpClient client, string query) =>
        (await client.GetFromJsonAsync<PagedResult<RequestResponseDto>>($"/api/requests{query}", Json))!.Items.Select(r => r.Id).ToList();

    private static async Task<RequestResponseDto> CreateAsync(HttpClient client, string title)
    {
        var response = await client.PostAsJsonAsync("/api/requests", new { title, description = "For the screens." });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<RequestResponseDto>(Json))!;
    }

    private static async Task<RequestResponseDto> OkAsync(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<RequestResponseDto>(Json))!;
    }
}
