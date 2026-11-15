using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.Core.Api.Contracts;

namespace ForgeSuite.IntegrationTests.Core;

/// <summary>
/// P6-4b (ADR-004 amendment): departments and positions are edited optimistically (If-Match required on PUT, checked on
/// deactivate/reactivate when sent), record who created and last changed them, and can be reactivated when what they
/// hang off is active.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class OrganizationEditingTests(ForgeSuiteApiFactory factory)
{
    private const string FirstAdmin = "org-edit-admin-one";
    private const string SecondAdmin = "org-edit-admin-two";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _first = factory.CreateClientAs(FirstAdmin, Roles.Admin);
    private readonly HttpClient _second = factory.CreateClientAs(SecondAdmin, Roles.Admin);

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20].ToUpperInvariant();

    [Fact]
    public async Task EditingADepartment_NeedsIfMatch_RefusesAStaleOne_AndNamesWhoChangedIt()
    {
        var department = await CreateDepartmentAsync(_first, Unique("EDT"), "Before", null);
        Assert.Equal((FirstAdmin, FirstAdmin), (department.CreatedByName, department.UpdatedByName));

        var missing = await _second.PutAsJsonAsync($"/api/org/departments/{department.Id}", new { name = "No version" });
        await AssertProblemAsync(missing, HttpStatusCode.PreconditionRequired, "concurrency.if_match_required");

        var renamed = await PutAsync(_second, $"/api/org/departments/{department.Id}", new { name = "After" }, department.ETag);
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        var after = (await renamed.Content.ReadFromJsonAsync<DepartmentDto>(Json))!;
        Assert.Equal(("After", FirstAdmin, SecondAdmin), (after.Name, after.CreatedByName, after.UpdatedByName));
        Assert.NotEqual(department.ETag, after.ETag);
        Assert.Equal(after.ETag, renamed.Headers.ETag?.Tag);

        // The first admin still has the old version open: their save must not overwrite the second admin's.
        var stale = await PutAsync(_first, $"/api/org/departments/{department.Id}", new { name = "Overwrite" }, department.ETag);
        await AssertProblemAsync(stale, HttpStatusCode.PreconditionFailed, "concurrency.stale");
        Assert.Equal("After", (await GetAsync<DepartmentDto>($"/api/org/departments/{department.Id}")).Name);
    }

    [Fact]
    public async Task EditingAPosition_NeedsIfMatch_AndRefusesAStaleOne_ListsCarryVersionsAndNames()
    {
        var department = await CreateDepartmentAsync(_first, Unique("PED"), "Positions", null);
        var position = await CreatePositionAsync(department.Id, "Clerk", null);
        var body = new { departmentId = department.Id, title = "Senior Clerk", rank = 5 };

        await AssertProblemAsync(await _first.PutAsJsonAsync($"/api/org/positions/{position.Id}", body),
            HttpStatusCode.PreconditionRequired, "concurrency.if_match_required");
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(_second, $"/api/org/positions/{position.Id}", body, position.ETag)).StatusCode);
        await AssertProblemAsync(await PutAsync(_first, $"/api/org/positions/{position.Id}", body with { rank = 9 }, position.ETag),
            HttpStatusCode.PreconditionFailed, "concurrency.stale");

        var listed = Assert.Single(await GetAsync<List<PositionDto>>($"/api/org/positions?departmentId={department.Id}"));
        Assert.Equal(("Senior Clerk", 5, FirstAdmin, SecondAdmin), (listed.Title, listed.Rank, listed.CreatedByName, listed.UpdatedByName));
        Assert.Equal((await GetAsync<PositionDto>($"/api/org/positions/{position.Id}")).ETag, listed.ETag); // the list's version works for an edit
    }

    [Fact]
    public async Task Deactivate_ChecksIfMatchWhenSent()
    {
        var department = await CreateDepartmentAsync(_first, Unique("DEA"), "Short-lived", null);
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(_first, $"/api/org/departments/{department.Id}", new { name = "Renamed" }, department.ETag)).StatusCode);

        await AssertProblemAsync(await PostAsync($"/api/org/departments/{department.Id}/deactivate", department.ETag),
            HttpStatusCode.PreconditionFailed, "concurrency.stale");
        var deactivated = await PostAsync($"/api/org/departments/{department.Id}/deactivate", null); // without If-Match: allowed
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        Assert.False((await deactivated.Content.ReadFromJsonAsync<DepartmentDto>(Json))!.IsActive);
    }

    [Fact]
    public async Task ADepartment_IsReactivatedOnlyUnderAnActiveParent()
    {
        var parent = await CreateDepartmentAsync(_first, Unique("PAR"), "Parent", null);
        var child = await CreateDepartmentAsync(_first, Unique("CHI"), "Child", parent.Id);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync($"/api/org/departments/{child.Id}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync($"/api/org/departments/{parent.Id}/deactivate", null)).StatusCode);

        await AssertProblemAsync(await PostAsync($"/api/org/departments/{child.Id}/reactivate", null), HttpStatusCode.Conflict, "department.parent_inactive");

        Assert.Equal(HttpStatusCode.OK, (await PostAsync($"/api/org/departments/{parent.Id}/reactivate", null)).StatusCode);
        var back = await PostAsync($"/api/org/departments/{child.Id}/reactivate", null);
        Assert.Equal(HttpStatusCode.OK, back.StatusCode);
        Assert.True((await back.Content.ReadFromJsonAsync<DepartmentDto>(Json))!.IsActive);
    }

    [Fact]
    public async Task APosition_IsReactivatedOnlyInAnActiveDepartment_ReportingToAnActivePosition()
    {
        var department = await CreateDepartmentAsync(_first, Unique("REA"), "Reactivation", null);
        var boss = await CreatePositionAsync(department.Id, "Boss", null);
        var worker = await CreatePositionAsync(department.Id, "Worker", boss.Id);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync($"/api/org/positions/{worker.Id}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync($"/api/org/positions/{boss.Id}/deactivate", null)).StatusCode);

        await AssertProblemAsync(await PostAsync($"/api/org/positions/{worker.Id}/reactivate", null), HttpStatusCode.Conflict, "position.manager_inactive");

        Assert.Equal(HttpStatusCode.OK, (await PostAsync($"/api/org/departments/{department.Id}/deactivate", null)).StatusCode);
        await AssertProblemAsync(await PostAsync($"/api/org/positions/{boss.Id}/reactivate", null), HttpStatusCode.Conflict, "position.department_inactive");

        Assert.Equal(HttpStatusCode.OK, (await PostAsync($"/api/org/departments/{department.Id}/reactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync($"/api/org/positions/{boss.Id}/reactivate", null)).StatusCode);
        var back = await PostAsync($"/api/org/positions/{worker.Id}/reactivate", null);
        Assert.Equal(HttpStatusCode.OK, back.StatusCode);
        Assert.Equal((true, (int?)boss.Id), ((await back.Content.ReadFromJsonAsync<PositionDto>(Json))!.IsActive, (await GetAsync<PositionDto>($"/api/org/positions/{worker.Id}")).ReportsToPositionId));
    }

    [Fact]
    public async Task OnlyAdmins_Reactivate()
    {
        var department = await CreateDepartmentAsync(_first, Unique("NOA"), "Admins only", null);
        var requester = factory.CreateClientAs("org-edit-requester", Roles.Requester);

        Assert.Equal(HttpStatusCode.Forbidden, (await requester.PostAsync($"/api/org/departments/{department.Id}/reactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await requester.PostAsync($"/api/org/positions/{int.MaxValue}/reactivate", null)).StatusCode);
    }

    // ---------- helpers ----------

    private Task<HttpResponseMessage> PostAsync(string path, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (ifMatch is not null)
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        return _first.SendAsync(request);
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, string path, object body, string eTag)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, path) { Content = JsonContent.Create(body) };
        request.Headers.TryAddWithoutValidation("If-Match", eTag);
        return client.SendAsync(request);
    }

    private async Task<T> GetAsync<T>(string path) => (await _first.GetFromJsonAsync<T>(path, Json))!;

    private static async Task<DepartmentDto> CreateDepartmentAsync(HttpClient admin, string code, string name, int? parentId)
    {
        var response = await admin.PostAsJsonAsync("/api/org/departments", new { code, name, parentDepartmentId = parentId });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DepartmentDto>(Json))!;
    }

    private async Task<PositionDto> CreatePositionAsync(int departmentId, string title, int? reportsTo)
    {
        var response = await _first.PostAsJsonAsync("/api/org/positions", new { departmentId, title, rank = 1, reportsToPositionId = reportsTo });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PositionDto>(Json))!;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }
}
