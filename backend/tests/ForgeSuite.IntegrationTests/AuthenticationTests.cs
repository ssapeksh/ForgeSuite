using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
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

    [Fact]
    public async Task List_AnyAuthenticatedUser_Returns200()
    {
        var response = await factory.CreateClientAs("dave", Roles.Approver).GetAsync("/api/requests");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Create_WithoutRequesterRole_Returns403()
    {
        var response = await factory.CreateClientAs("erin", Roles.Approver).PostAsJsonAsync("/api/requests", ValidBody);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Create_SetsCreatedByToTheCallersAppUserId_AndProvisionsTheUserOnce()
    {
        var client = factory.CreateClientAs("bob", Roles.Requester);

        var first = await CreateAsync(client);
        var second = await CreateAsync(client);

        Assert.Equal(first.CreatedBy, second.CreatedBy);
        var users = await AppUsersWithSubjectAsync("bob");
        var user = Assert.Single(users);
        Assert.Equal(user.Id, first.CreatedBy);
        Assert.Equal("bob", user.DisplayName);
    }

    [Fact]
    public async Task Create_ConcurrentFirstRequestsFromANewUser_ProvisionExactlyOneUser()
    {
        var client = factory.CreateClientAs("carol", Roles.Requester);

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => CreateAsync(client)));

        var user = Assert.Single(await AppUsersWithSubjectAsync("carol"));
        Assert.All(responses, r => Assert.Equal(user.Id, r.CreatedBy));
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
