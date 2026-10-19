using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.Modules.FlowForge.Api.Contracts;
using ForgeSuite.Modules.FlowForge.Domain;

namespace ForgeSuite.IntegrationTests.FlowForge;

[Collection(ApiCollection.Name)]
public sealed class RequestsEndpointTests(ForgeSuiteApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly HttpClient _client = factory.CreateClientAs("alice", Roles.Requester);

    [Fact]
    public async Task Create_ThenGetById_ReturnsPersistedDraft()
    {
        var createResponse = await _client.PostAsJsonAsync("/api/requests",
            new { title = "Laptop for new hire", description = "Standard developer laptop." });

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        Assert.NotNull(createResponse.Headers.Location);
        var created = await createResponse.Content.ReadFromJsonAsync<RequestResponseDto>(Json);
        Assert.NotNull(created);

        var fetched = await _client.GetFromJsonAsync<RequestResponseDto>(createResponse.Headers.Location, Json);

        Assert.NotNull(fetched);
        Assert.Equal(created.Id, fetched.Id);
        Assert.Equal("Laptop for new hire", fetched.Title);
        Assert.Equal(RequestStatus.Draft, fetched.Status);
    }

    [Fact]
    public async Task GetById_UnknownId_Returns404()
    {
        var response = await _client.GetAsync($"/api/requests/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Create_BlankTitle_ReturnsValidationProblem()
    {
        var response = await _client.PostAsJsonAsync("/api/requests",
            new { title = "   ", description = "Valid description." });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 0)]
    [InlineData(1, Paging.MaxPageSize + 1)]
    public async Task List_InvalidPaging_ReturnsValidationProblem(int page, int pageSize)
    {
        var response = await _client.GetAsync($"/api/requests?page={page}&pageSize={pageSize}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task List_ReturnsPagedEnvelope()
    {
        await _client.PostAsJsonAsync("/api/requests",
            new { title = "Office chairs", description = "Two ergonomic chairs." });

        var result = await _client.GetFromJsonAsync<PagedResult<RequestResponseDto>>(
            "/api/requests?page=1&pageSize=5", Json);

        Assert.NotNull(result);
        Assert.Equal(1, result.Page);
        Assert.Equal(5, result.PageSize);
        Assert.True(result.TotalCount >= 1);
        Assert.InRange(result.Items.Count, 1, 5);
    }
}
