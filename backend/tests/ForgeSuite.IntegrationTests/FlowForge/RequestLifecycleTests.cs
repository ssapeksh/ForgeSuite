using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.Modules.FlowForge.Api.Contracts;
using ForgeSuite.Modules.FlowForge.Domain;

namespace ForgeSuite.IntegrationTests.FlowForge;

/// <summary>Draft → submit → approve/reject, routed one level up the organisation (ADR-009/010).</summary>
[Collection(ApiCollection.Name)]
public sealed class RequestLifecycleTests(ForgeSuiteApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    [Fact]
    public async Task FullLifecycle_EngineerSubmits_TeamLeadApproves()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        var bob = org.ClientFor(await org.PersonAsync("bob", org.TeamLead));

        var draft = await CreateAsync(alice, new { title = "Laptop", description = "Developer laptop", requestTypeCode = "purchase", amount = 85000.50m, priority = "High" });
        Assert.Equal(("PURCHASE", 85000.50m, "INR", RequestPriority.High), (draft.RequestTypeCode, draft.Amount!.Value, draft.Currency, draft.Priority));
        Assert.Equal(org.DepartmentId, draft.DepartmentId);

        var submitted = await OkAsync(alice.PostAsync($"/api/requests/{draft.Id}/submit", null));
        Assert.Equal(RequestStatus.PendingApproval, submitted.Status);
        var step = Assert.Single(submitted.ApprovalSteps);
        Assert.Equal((org.TeamLead, ApprovalStepStatus.Pending), (step.ApproverPositionId, step.Status));

        var waiting = await bob.GetFromJsonAsync<PagedResult<RequestResponseDto>>("/api/requests/awaiting-my-approval", Json);
        Assert.Contains(waiting!.Items, r => r.Id == draft.Id);

        var approved = await OkAsync(bob.PostAsync($"/api/requests/{draft.Id}/approve", null));
        Assert.Equal(RequestStatus.Approved, approved.Status);
        Assert.Equal(ApprovalStepStatus.Approved, approved.ApprovalSteps[0].Status);
        Assert.NotNull(approved.ApprovalSteps[0].DecidedBy);

        var afterwards = await bob.GetFromJsonAsync<PagedResult<RequestResponseDto>>("/api/requests/awaiting-my-approval", Json);
        Assert.DoesNotContain(afterwards!.Items, r => r.Id == draft.Id);
    }

    [Fact]
    public async Task VacantTeamLead_RoutesToTheManager()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        var carol = org.ClientFor(await org.PersonAsync("carol", org.Manager));
        var draft = await CreateAsync(alice, new { title = "Chairs", description = "Two ergonomic chairs" });

        var submitted = await OkAsync(alice.PostAsync($"/api/requests/{draft.Id}/submit", null));

        var step = Assert.Single(submitted.ApprovalSteps);
        Assert.Equal(org.Manager, step.ApproverPositionId);
        Assert.Equal("Skipped Team Lead (vacant); routed to Manager.", step.Note);
        Assert.Equal(RequestStatus.Approved, (await OkAsync(carol.PostAsync($"/api/requests/{draft.Id}/approve", null))).Status);
    }

    [Fact]
    public async Task CreatorWhoAlsoHoldsTheManagerPosition_CannotApprove_ButTheRequestRoutesPastThem()
    {
        var org = await TestOrganization.CreateAsync(factory);
        // Alice is an Engineer AND (second assignment) the only Team Lead.
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer, org.TeamLead));
        await org.PersonAsync("carol", org.Manager);
        var draft = await CreateAsync(alice, new { title = "Monitor", description = "27-inch monitor" });

        var submitted = await OkAsync(alice.PostAsync($"/api/requests/{draft.Id}/submit", null));

        Assert.Equal(org.Manager, submitted.ApprovalSteps[0].ApproverPositionId);
        await AssertProblemAsync(alice.PostAsync($"/api/requests/{draft.Id}/approve", null), HttpStatusCode.Forbidden, "request.self_approval");
    }

    [Fact]
    // ADR-013 changed this test on purpose: someone who can't see the request gets 404 (it doesn't exist for them);
    // someone who can see it but doesn't hold the step's position still gets 403 request.not_approver.
    public async Task SomeoneWhoDoesNotHoldTheStepPosition_Gets404IfTheyCantSeeIt_403IfTheyCan()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        await org.PersonAsync("bob", org.TeamLead);
        var dave = org.ClientFor(await org.PersonAsync("dave", org.Engineer)); // a peer, not the approver
        var draft = await CreateAsync(alice, new { title = "Desk", description = "Standing desk" });
        await OkAsync(alice.PostAsync($"/api/requests/{draft.Id}/submit", null));

        await AssertProblemAsync(dave.PostAsync($"/api/requests/{draft.Id}/approve", null), HttpStatusCode.NotFound, "request.not_found");
        // Admins see every request, but seeing isn't deciding: approvals come from positions (ADR-009).
        await AssertProblemAsync(org.Admin.PostAsync($"/api/requests/{draft.Id}/approve", null), HttpStatusCode.Forbidden, "request.not_approver");
    }

    [Fact]
    public async Task NobodyAbove_SubmitReturns409NoApprover()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var head = org.ClientFor(await org.PersonAsync("head", org.Manager)); // top of the chain
        var draft = await CreateAsync(head, new { title = "Budget", description = "Team budget" });

        await AssertProblemAsync(head.PostAsync($"/api/requests/{draft.Id}/submit", null), HttpStatusCode.Conflict, "request.no_approver");
    }

    [Fact]
    public async Task CreatorWithoutAnyPosition_CanDraft_ButSubmitReturns409NoAssignment()
    {
        var loner = factory.CreateClientAs($"loner-{Guid.NewGuid():N}", "Requester");
        var draft = await CreateAsync(loner, new { title = "Pens", description = "Box of pens" });
        Assert.Null(draft.RaisedFromAssignmentId);

        await AssertProblemAsync(loner.PostAsync($"/api/requests/{draft.Id}/submit", null), HttpStatusCode.Conflict, "request.no_assignment");
    }

    [Fact]
    public async Task Reject_MarksTheRequestRejected()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        var bob = org.ClientFor(await org.PersonAsync("bob", org.TeamLead));
        var draft = await CreateAsync(alice, new { title = "Travel", description = "Conference travel" });
        await OkAsync(alice.PostAsync($"/api/requests/{draft.Id}/submit", null));

        var rejected = await OkAsync(bob.PostAsJsonAsync($"/api/requests/{draft.Id}/reject", new { comment = "Use the travel budget" }));

        Assert.Equal(RequestStatus.Rejected, rejected.Status);
        Assert.Equal(ApprovalStepStatus.Rejected, rejected.ApprovalSteps[0].Status);
        await AssertProblemAsync(bob.PostAsync($"/api/requests/{draft.Id}/approve", null), HttpStatusCode.Conflict, "request.not_pending");
    }

    [Fact]
    // ADR-013 changed this test on purpose: a draft is visible only to its creator, so bob gets 404 before the submit;
    // after it the request is routed to his position, he can see it, and editing it is 403 request.not_creator.
    public async Task UpdateDraft_ByTheCreatorWorks_BySomeoneElse404ThenAfterSubmit403_ByTheCreatorAfterSubmit409()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        var bob = org.ClientFor(await org.PersonAsync("bob", org.TeamLead));
        var draft = await CreateAsync(alice, new { title = "Laptop", description = "Developer laptop" });
        var update = new { title = "Laptop (16 GB)", description = "Developer laptop, 16 GB RAM", priority = "Urgent" };

        var updated = await OkAsync(alice.PutAsync($"/api/requests/{draft.Id}", update, draft.ETag));
        Assert.Equal(("Laptop (16 GB)", RequestPriority.Urgent), (updated.Title, updated.Priority));

        await AssertProblemAsync(bob.PutAsync($"/api/requests/{draft.Id}", update, updated.ETag), HttpStatusCode.NotFound, "request.not_found");

        var submitted = await OkAsync(alice.PostAsync($"/api/requests/{draft.Id}/submit", null));
        await AssertProblemAsync(bob.PutAsync($"/api/requests/{draft.Id}", update, submitted.ETag), HttpStatusCode.Forbidden, "request.not_creator");
        await AssertProblemAsync(alice.PutAsync($"/api/requests/{draft.Id}", update, submitted.ETag), HttpStatusCode.Conflict, "request.not_draft");
    }

    /// <summary>
    /// Low is the enum's CLR default. With a database default of Normal and no sentinel, EF would leave the column
    /// out of the INSERT and every Low request would silently become Normal (see BusinessRequestConfiguration).
    /// </summary>
    [Theory]
    [InlineData("Low")]
    [InlineData("Urgent")]
    public async Task Create_PersistsEveryPriority_IncludingTheEnumDefault(string priority)
    {
        var client = factory.CreateClientAs($"prio-{Guid.NewGuid():N}", "Requester");
        var created = await CreateAsync(client, new { title = "Priority check", description = "Round-trip the priority", priority });

        var fetched = await client.GetFromJsonAsync<RequestResponseDto>($"/api/requests/{created.Id}", Json);

        Assert.Equal(Enum.Parse<RequestPriority>(priority), fetched!.Priority);
    }

    [Fact]
    public async Task Create_WithoutPriorityOrType_DefaultsToNormalGeneral()
    {
        var client = factory.CreateClientAs($"defaults-{Guid.NewGuid():N}", "Requester");

        var created = await CreateAsync(client, new { title = "Defaults", description = "No type or priority given" });

        Assert.Equal(("GENERAL", RequestPriority.Normal, (decimal?)null), (created.RequestTypeCode, created.Priority, created.Amount));
    }

    [Fact]
    public async Task Create_WithAnUnknownRequestType_Returns400()
    {
        var client = factory.CreateClientAs("typo-user", "Requester");

        var response = client.PostAsJsonAsync("/api/requests", new { title = "Laptop", description = "Developer laptop", requestTypeCode = "NOPE" });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "request_type.unknown");
    }

    [Fact]
    public async Task Create_FromSomeoneElsesAssignment_Returns403()
    {
        var org = await TestOrganization.CreateAsync(factory);
        await org.PersonAsync("bob", org.TeamLead);
        var mallory = org.ClientFor(await org.PersonAsync("mallory", org.Engineer));
        var bobsAssignment = await FindAssignmentIdAsync(org.TeamLead);

        var response = mallory.PostAsJsonAsync("/api/requests",
            new { title = "Sneaky", description = "Raise as Bob's position", assignmentId = bobsAssignment });

        await AssertProblemAsync(response, HttpStatusCode.Forbidden, "request.assignment_not_yours");
    }

    [Fact]
    public async Task Submit_AnUnknownRequest_Returns404()
    {
        var client = factory.CreateClientAs("anyone", "Requester");

        await AssertProblemAsync(client.PostAsync($"/api/requests/{Guid.NewGuid()}/submit", null), HttpStatusCode.NotFound, "request.not_found");
    }

    private async Task<int> FindAssignmentIdAsync(int positionId)
    {
        var admin = factory.CreateClientAs("lookup-admin", "Admin");
        var assignments = await admin.GetFromJsonAsync<List<ForgeSuite.Modules.Core.Api.Contracts.AssignmentDto>>(
            $"/api/org/assignments?positionId={positionId}", Json);
        return Assert.Single(assignments!).Id;
    }

    private static async Task<RequestResponseDto> CreateAsync(HttpClient client, object body)
    {
        var response = await client.PostAsJsonAsync("/api/requests", body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"create → {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<RequestResponseDto>(Json))!;
    }

    private static async Task<RequestResponseDto> OkAsync(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"→ {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<RequestResponseDto>(Json))!;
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
