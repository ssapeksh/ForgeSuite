using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.Core.Api.Contracts;
using ForgeSuite.Modules.Core.Domain;
using ForgeSuite.Modules.FlowForge.Api.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.IntegrationTests.Core;

/// <summary>ADR-012: the account approval gate and the account lifecycle, through the real API.</summary>
[Collection(ApiCollection.Name)]
public sealed class UserLifecycleTests(ForgeSuiteApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _admin = factory.CreateClientAs($"lifecycle-admin-{Guid.NewGuid():N}", Roles.Admin);

    // ---------- The gate ----------

    [Fact]
    public async Task NewUser_IsPending_AndGets403UserNotActive_EverywhereButMe()
    {
        var newcomer = factory.CreatePendingClientAs(Unique("newcomer"), Roles.Requester);

        var me = await MeAsync(newcomer);
        Assert.Equal(UserStatus.Pending, me.Status);

        foreach (var call in new Func<Task<HttpResponseMessage>>[]
                 {
                     () => newcomer.GetAsync("/api/requests"),
                     () => newcomer.PostAsJsonAsync("/api/requests", new { title = "Laptop", description = "For work" }),
                     () => newcomer.GetAsync("/api/org/departments"),
                 })
        {
            await AssertNotActiveAsync(await call(), UserStatus.Pending);
        }
    }

    [Fact]
    public async Task PendingUser_OnAnAdminEndpoint_IsToldTheAccountIsNotActive_NotJustForbidden()
    {
        var newcomer = factory.CreatePendingClientAs(Unique("curious"), Roles.Requester);

        await AssertNotActiveAsync(await newcomer.GetAsync("/api/users"), UserStatus.Pending);
    }

    [Fact]
    public async Task NewUser_WhoseTokenSaysAdmin_IsActiveStraightAway()
    {
        var firstAdmin = factory.CreatePendingClientAs(Unique("first-admin"), Roles.Admin);

        Assert.Equal(UserStatus.Active, (await MeAsync(firstAdmin)).Status);
        Assert.Equal(HttpStatusCode.OK, (await firstAdmin.GetAsync("/api/users?status=Pending")).StatusCode);
    }

    /// <summary>External endpoints (ADR-018) carry the API-key gate instead; AccessGateTests checks the split.</summary>
    [Fact]
    public async Task EveryControllerEndpoint_CarriesTheGate_AndOnlyMeLetsInactiveUsersIn()
    {
        var actions = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .Where(e => e.Metadata.GetMetadata<ControllerActionDescriptor>() is not null)
            .Where(e => e.Metadata.GetMetadata<ExternalApiAttribute>() is null)
            .ToList();
        Assert.NotEmpty(actions);

        Assert.All(actions, e => Assert.True(
            e.Metadata.GetOrderedMetadata<IAuthorizeData>().Any(a => a.Policy == Policies.ActiveUser),
            $"{e.DisplayName} has no ActiveUser policy"));
        Assert.DoesNotContain(actions, e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null);

        var open = actions.Where(e => e.Metadata.GetMetadata<AllowInactiveUserAttribute>() is not null)
            .Select(e => $"{e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Single()} {((RouteEndpoint)e).RoutePattern.RawText}");
        Assert.Equal(["GET api/users/me"], open);
    }

    // ---------- Approve ----------

    [Fact]
    public async Task Approve_WithAPosition_ActivatesTheAccount_AndAssignsItAsPrimary_InOneStep()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var (client, userId) = await SignUpAsync("ivan");

        var pending = await ListAsync("Pending");
        Assert.Contains(pending, u => u.Id == userId);

        var response = await _admin.PostAsJsonAsync($"/api/users/{userId}/approve", new { positionId = org.Engineer });
        var approved = await ReadAsync<UserDto>(response);

        Assert.Equal(UserStatus.Active, approved.Status);
        Assert.Equal(approved.ETag, response.Headers.ETag?.ToString());
        Assert.Equal(await AdminIdAsync(), approved.StatusChangedBy);
        var me = await MeAsync(client);
        Assert.Equal((UserStatus.Active, org.Engineer, true), (me.Status, Assert.Single(me.Assignments).PositionId, me.Assignments[0].IsPrimary));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/requests")).StatusCode);
    }

    [Fact]
    public async Task Approve_WithAnUnknownPosition_Is404_AndTheAccountStaysPending()
    {
        var (_, userId) = await SignUpAsync("judy");

        var response = await _admin.PostAsJsonAsync($"/api/users/{userId}/approve", new { positionId = int.MaxValue });

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "position.not_found");
        Assert.Equal(UserStatus.Pending, (await GetAsync(userId)).Status);
    }

    [Fact]
    public async Task Approve_AnActiveAccount_Is409InvalidTransition()
    {
        var (_, userId) = await SignUpAsync("ken");
        await ReadAsync<UserDto>(await _admin.PostAsync($"/api/users/{userId}/approve", null));

        await AssertProblemAsync(await _admin.PostAsync($"/api/users/{userId}/approve", null), HttpStatusCode.Conflict, "user.invalid_transition");
    }

    [Fact]
    public async Task Approve_AnUnknownUser_Is404()
    {
        await AssertProblemAsync(await _admin.PostAsync($"/api/users/{Guid.NewGuid()}/approve", null), HttpStatusCode.NotFound, "user.not_found");
    }

    // ---------- Reject, deactivate, reactivate ----------

    [Theory]
    [InlineData(null)]
    [InlineData("{}")]
    [InlineData("{\"reason\":\"  \"}")]
    public async Task Reject_WithoutAReason_Is400_WithACode(string? body)
    {
        var (_, userId) = await SignUpAsync("leo");
        var content = body is null ? null : new StringContent(body, System.Text.Encoding.UTF8, "application/json");

        await AssertProblemAsync(await _admin.PostAsync($"/api/users/{userId}/reject", content), HttpStatusCode.BadRequest, "user.reason_required");
        Assert.Equal(UserStatus.Pending, (await GetAsync(userId)).Status);
    }

    [Fact]
    public async Task Rejected_IsKeptOut_WithTheReasonStored_AndCanStillBeApproved()
    {
        var (client, userId) = await SignUpAsync("mallory");

        var rejected = await ReadAsync<UserDto>(await _admin.PostAsJsonAsync($"/api/users/{userId}/reject", new { reason = "Not an employee" }));
        Assert.Equal((UserStatus.Rejected, "Not an employee"), (rejected.Status, rejected.StatusReason));
        await AssertNotActiveAsync(await client.GetAsync("/api/requests"), UserStatus.Rejected);

        await ReadAsync<UserDto>(await _admin.PostAsync($"/api/users/{userId}/approve", null));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/requests")).StatusCode);
    }

    [Fact]
    public async Task Deactivate_LocksTheUserOut_Reactivate_LetsThemBackIn()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var subject = await org.PersonAsync("nina", org.Engineer);
        var nina = org.ClientFor(subject);
        var userId = (await MeAsync(nina)).Id;

        await ReadAsync<UserDto>(await _admin.PostAsJsonAsync($"/api/users/{userId}/deactivate", new { reason = "Left the company" }));
        await AssertNotActiveAsync(await nina.GetAsync("/api/requests"), UserStatus.Deactivated);
        Assert.Equal(UserStatus.Deactivated, (await MeAsync(nina)).Status);

        await ReadAsync<UserDto>(await _admin.PostAsync($"/api/users/{userId}/reactivate", null));
        Assert.Equal(HttpStatusCode.OK, (await nina.GetAsync("/api/requests")).StatusCode);
    }

    [Fact]
    public async Task Admin_CannotDeactivateTheirOwnAccount()
    {
        var response = await _admin.PostAsJsonAsync($"/api/users/{await AdminIdAsync()}/deactivate", new { reason = "Oops" });

        await AssertProblemAsync(response, HttpStatusCode.Forbidden, "user.self_action");
    }

    [Fact]
    public async Task StatusActions_NeedTheAdminRole()
    {
        var (_, userId) = await SignUpAsync("oscar");
        var requester = factory.CreateClientAs(Unique("not-admin"), Roles.Requester);

        Assert.Equal(HttpStatusCode.Forbidden, (await requester.PostAsync($"/api/users/{userId}/approve", null)).StatusCode);
    }

    // ---------- Concurrency (ETag) ----------

    [Fact]
    public async Task StaleIfMatch_Is412_ButTheUserSigningIn_DoesNotMakeTheAdminsETagStale()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var subject = await org.PersonAsync("peggy", org.Engineer); // pre-provisioned: never seen yet
        var users = await ListAsync(null);
        var before = users.Single(u => u.ExternalSubjectId == subject);
        Assert.Null(before.LastSeenAtUtc);

        await MeAsync(org.ClientFor(subject)); // first sign-in writes LastSeenAtUtc
        var after = await GetAsync(before.Id);
        Assert.NotNull(after.LastSeenAtUtc);
        Assert.Equal(before.ETag, after.ETag);

        var deactivated = await ReadAsync<UserDto>(await _admin.SendAsync(
            HttpMethod.Post, $"/api/users/{before.Id}/deactivate", new { reason = "Leave" }, before.ETag));
        Assert.NotEqual(before.ETag, deactivated.ETag);

        var stale = await _admin.SendAsync(HttpMethod.Post, $"/api/users/{before.Id}/reactivate", null, before.ETag);
        await AssertProblemAsync(stale, HttpStatusCode.PreconditionFailed, "concurrency.stale");
    }

    [Fact]
    public async Task TwoAdminsDecidingAtTheSameMoment_ExactlyOneWins()
    {
        var (_, userId) = await SignUpAsync("quinn");
        var other = factory.CreateClientAs(Unique("other-admin"), Roles.Admin);

        // Two rejections: whichever runs second must lose, whether it saw the first one's result (409
        // user.invalid_transition) or raced it to the save (409 concurrency.conflict, the StatusVersion token).
        // (Approve vs reject would be a bad test: reject-then-approve is a legal sequence.)
        var responses = await Task.WhenAll(
            _admin.PostAsJsonAsync($"/api/users/{userId}/reject", new { reason = "Duplicate account" }),
            other.PostAsJsonAsync($"/api/users/{userId}/reject", new { reason = "Unknown person" }));

        var winner = await ReadAsync<UserDto>(Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal((winner.StatusReason, 1), ((await GetAsync(userId)).StatusReason, int.Parse(winner.ETag.Trim('"')[1..])));
    }

    // ---------- Effects elsewhere ----------

    [Fact]
    public async Task DeactivatedTeamLead_IsSkipped_AndTheRequestRoutesToTheManager()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        var bob = org.ClientFor(await org.PersonAsync("bob", org.TeamLead));
        await org.PersonAsync("carol", org.Manager);
        await ReadAsync<UserDto>(await _admin.PostAsJsonAsync($"/api/users/{(await MeAsync(bob)).Id}/deactivate", new { reason = "On leave" }));

        var draft = await ReadAsync<RequestResponseDto>(await alice.PostAsJsonAsync("/api/requests", new { title = "Desk", description = "Standing desk" }), HttpStatusCode.Created);
        var submitted = await ReadAsync<RequestResponseDto>(await alice.PostAsync($"/api/requests/{draft.Id}/submit", null));

        var step = Assert.Single(submitted.ApprovalSteps);
        Assert.Equal((org.Manager, "Skipped Team Lead (vacant); routed to Manager."), (step.ApproverPositionId, step.Note));
    }

    [Fact]
    public async Task FirstSignIn_WithAnEmailAnotherAccountUses_IsCreatedWithoutIt_NotA500()
    {
        // ISSUE-027: the email is taken by a pre-provisioned account with a different subject.
        var email = $"{Unique("rita")}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _admin.PostAsJsonAsync("/api/users",
            new { externalSubjectId = Unique("rita-old"), displayName = "Rita (old)", email })).StatusCode);

        var client = factory.CreateClientWithToken(factory.Tokens.CreateWithEmail(Unique("rita-new"), email, Roles.Requester));
        var me = await MeAsync(client);

        Assert.Equal((UserStatus.Pending, (string?)null), (me.Status, me.Email));
    }

    // ---------- Helpers ----------

    private static string Unique(string name) => $"{name}-{Guid.NewGuid():N}"[..20];

    /// <summary>A brand-new self-registered user who has signed in once: Pending, with their account id.</summary>
    private async Task<(HttpClient Client, Guid UserId)> SignUpAsync(string name)
    {
        var client = factory.CreatePendingClientAs(Unique(name), Roles.Requester);
        return (client, (await MeAsync(client)).Id);
    }

    private async Task<Guid> AdminIdAsync() => (await MeAsync(_admin)).Id;

    private static async Task<MeDto> MeAsync(HttpClient client) => await ReadAsync<MeDto>(await client.GetAsync("/api/users/me"));

    private async Task<UserDto> GetAsync(Guid id) => await ReadAsync<UserDto>(await _admin.GetAsync($"/api/users/{id}"));

    private async Task<List<UserDto>> ListAsync(string? status) =>
        await ReadAsync<List<UserDto>>(await _admin.GetAsync(status is null ? "/api/users" : $"/api/users?status={status}"));

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task AssertNotActiveAsync(HttpResponseMessage response, UserStatus status)
    {
        var problem = await AssertProblemAsync(response, HttpStatusCode.Forbidden, "user.not_active");
        Assert.Equal(status.ToString(), problem.Extensions["accountStatus"]?.ToString());
    }

    private static async Task<ProblemDetails> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.True(response.StatusCode == status, $"expected {(int)status}, got {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        var problem = (await response.Content.ReadFromJsonAsync<ProblemDetails>(Json))!;
        Assert.Equal(code, problem.Extensions["code"]?.ToString());
        return problem;
    }
}
