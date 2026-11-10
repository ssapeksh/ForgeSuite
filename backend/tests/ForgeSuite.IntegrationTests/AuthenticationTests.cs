using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.Core.Api.Contracts;
using ForgeSuite.Modules.Core.Infrastructure.Persistence;
using ForgeSuite.Modules.FlowForge.Api.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.IntegrationTests;

/// <summary>ADR-001: JWT authentication, roles and just-in-time user provisioning.</summary>
[Collection(ApiCollection.Name)]
public sealed class AuthenticationTests(ForgeSuiteApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly object ValidBody = new { title = "Laptop for new hire", description = "Standard developer laptop." };

    [Fact]
    public async Task ApiEndpoint_WithoutToken_Returns401_WithBearerChallenge()
    {
        var response = await factory.CreateClient().GetAsync("/api/requests");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.WwwAuthenticate, h => h.Scheme == "Bearer");
    }

    [Fact]
    public async Task ApiEndpoint_WithTokenSignedByUnknownKey_Returns401()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.CreateWithUnknownKey("mallory", Roles.Requester));

        var response = await client.GetAsync("/api/requests");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // Until Slice U3 this test pinned ISSUE-013 on purpose: any signed-in user could list every request. ADR-013
    // closed it, so it now proves the opposite: an active user with no requests and no positions lists nothing.
    [Fact]
    public async Task List_AUserWithNoRequestsAndNoPositions_SeesNone_EvenThoughOthersHaveSome()
    {
        await CreateAsync(factory.CreateClientAs("bob", Roles.Requester)); // someone else's request exists

        var response = await factory.CreateClientAs("dave", Roles.Approver).GetAsync("/api/requests");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = (await response.Content.ReadFromJsonAsync<ForgeSuite.BuildingBlocks.Pagination.PagedResult<RequestResponseDto>>(Json))!;
        Assert.Equal((0, 0), (page.Items.Count, page.TotalCount));
    }

    [Fact]
    public async Task Create_WithoutRequesterRole_Returns403()
    {
        var response = await factory.CreateClientAs("erin", Roles.Approver).PostAsJsonAsync("/api/requests", ValidBody);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // Gate 3: a refused token and a missing role carry no domain code, but they still answer in the same ProblemDetails
    // shape as every other error (UseStatusCodePages fills the framework's empty body), so a client parses every 4xx alike.
    [Fact]
    public async Task NoToken_AndAMissingRole_StillAnswerWithProblemDetails()
    {
        var unauthorized = await factory.CreateClient().GetAsync("/api/requests");
        var forbidden = await factory.CreateClientAs("erin", Roles.Approver).PostAsJsonAsync("/api/requests", ValidBody);

        foreach (var (response, status) in new[] { (unauthorized, 401), (forbidden, 403) })
        {
            Assert.Equal(status, (int)response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(status, problem.RootElement.GetProperty("status").GetInt32());
        }
    }

    [Fact]
    public async Task Create_SetsCreatedByToTheCallersAppUserId()
    {
        var client = factory.CreateClientAs("bob", Roles.Requester);

        var first = await CreateAsync(client);
        var second = await CreateAsync(client);

        Assert.Equal(first.CreatedBy, second.CreatedBy);
        var user = Assert.Single(await AppUsersWithSubjectAsync("bob"));
        Assert.Equal(user.Id, first.CreatedBy);
    }

    // Since ADR-012 a brand-new user's first call creates a Pending account, so these go through GET /api/users/me,
    // the one endpoint such a user may call.
    [Fact]
    public async Task FirstSignIn_ProvisionsTheUserOnce_FromTheTokensClaims()
    {
        var client = factory.CreatePendingClientAs("grace", Roles.Requester);

        var first = await MeAsync(client);
        var second = await MeAsync(client);

        var user = Assert.Single(await AppUsersWithSubjectAsync("grace"));
        Assert.Equal((user.Id, user.Id, "grace"), (first.Id, second.Id, user.DisplayName));
    }

    [Fact]
    public async Task FirstSignIn_ConcurrentFirstRequestsFromANewUser_ProvisionExactlyOneUser()
    {
        var client = factory.CreatePendingClientAs("heidi", Roles.Requester);

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => MeAsync(client)));

        var user = Assert.Single(await AppUsersWithSubjectAsync("heidi"));
        Assert.All(responses, r => Assert.Equal(user.Id, r.Id));
    }

    private static async Task<MeDto> MeAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/users/me");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<MeDto>(Json))!;
    }

    private static async Task<RequestResponseDto> CreateAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/requests", ValidBody);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<RequestResponseDto>(Json))!;
    }

    private async Task<List<Modules.Core.Domain.AppUser>> AppUsersWithSubjectAsync(string subject)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<CoreDbContext>().AppUsers
            .AsNoTracking().Where(x => x.ExternalSubjectId == subject).ToListAsync();
    }
}
