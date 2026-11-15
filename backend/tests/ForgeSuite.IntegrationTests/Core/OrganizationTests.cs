using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Contracts.Organization;
using ForgeSuite.Modules.Core.Api.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.IntegrationTests.Core;

/// <summary>ADR-009: departments, positions, assignments and the IOrganizationDirectory contract.</summary>
[Collection(ApiCollection.Name)]
public sealed class OrganizationTests(ForgeSuiteApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _admin = factory.CreateClientAs("org-admin", Roles.Admin);

    // The database is shared by every test in the collection, so codes and subjects are made unique.
    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20].ToUpperInvariant();

    [Fact]
    public async Task CreateDepartment_WithoutAdminRole_Returns403()
    {
        var requester = factory.CreateClientAs("not-an-admin", Roles.Requester);

        var response = await requester.PostAsJsonAsync("/api/org/departments", new { code = Unique("X"), name = "Nope" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task DepartmentTree_ShowsChildrenUnderTheirParent()
    {
        var parent = await CreateDepartmentAsync(Unique("PAR"), null);
        var child = await CreateDepartmentAsync(Unique("CHI"), parent.Id);

        var tree = await factory.CreateClientAs("any-user").GetFromJsonAsync<List<DepartmentNodeDto>>("/api/org/departments", Json);

        var parentNode = Assert.Single(tree!, n => n.Id == parent.Id);
        Assert.Contains(parentNode.Children, n => n.Id == child.Id);
        Assert.DoesNotContain(tree!, n => n.Id == child.Id); // not at the top level
    }

    [Fact]
    public async Task MoveDepartment_UnderItsOwnChild_Returns409WithCycleCode()
    {
        var parent = await CreateDepartmentAsync(Unique("CYA"), null);
        var child = await CreateDepartmentAsync(Unique("CYB"), parent.Id);

        var response = await PutAsync(_admin, $"/api/org/departments/{parent.Id}", new { name = "Parent", parentDepartmentId = child.Id }, parent.ETag);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "department.cycle");
    }

    [Fact]
    public async Task CreateDepartment_WithATakenCode_Returns409()
    {
        var code = Unique("DUP");
        await CreateDepartmentAsync(code, null);

        var response = await _admin.PostAsJsonAsync("/api/org/departments", new { code, name = "Again" });

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "department.code_taken");
    }

    [Fact]
    public async Task UnknownDepartment_Returns404ProblemDetails()
    {
        var response = await _admin.PostAsJsonAsync("/api/org/positions", new { departmentId = int.MaxValue, title = "Ghost", rank = 1 });

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "department.not_found");
    }

    [Fact]
    public async Task Position_ReportingToItsOwnSubordinate_Returns409WithCycleCode()
    {
        var department = await CreateDepartmentAsync(Unique("POS"), null);
        var head = await CreatePositionAsync(department.Id, "Head", 40, null);
        var lead = await CreatePositionAsync(department.Id, "Lead", 20, head.Id);

        var response = await PutAsync(_admin, $"/api/org/positions/{head.Id}",
            new { departmentId = department.Id, title = "Head", rank = 40, reportsToPositionId = lead.Id }, head.ETag);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "position.cycle");
    }

    [Fact]
    public async Task DeactivateDepartment_ThatStillHasPositions_Returns409()
    {
        var department = await CreateDepartmentAsync(Unique("DEA"), null);
        await CreatePositionAsync(department.Id, "Clerk", 1, null);

        var response = await _admin.PostAsync($"/api/org/departments/{department.Id}/deactivate", null);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "department.has_active_positions");
    }

    [Fact]
    public async Task Assignments_FirstIsPrimary_MakePrimarySwapsTheFlag_AndMeShowsThem()
    {
        var subject = Unique("sub").ToLowerInvariant();
        var user = await PreProvisionAsync(subject);
        var department = await CreateDepartmentAsync(Unique("ASG"), null);
        var engineer = await CreatePositionAsync(department.Id, "Engineer", 10, null);
        var onCall = await CreatePositionAsync(department.Id, "On-call Lead", 15, null);

        var first = await AssignAsync(user.Id, engineer.Id, makePrimary: false);
        var second = await AssignAsync(user.Id, onCall.Id, makePrimary: false);
        Assert.True(first.IsPrimary);
        Assert.False(second.IsPrimary);

        // Demote + promote in one request: needs the store's two-pass save to satisfy the unique index.
        var swapped = await _admin.PostAsync($"/api/org/assignments/{second.Id}/make-primary", null);
        Assert.Equal(HttpStatusCode.OK, swapped.StatusCode);

        // First login of the pre-provisioned user: the same AppUser, with both assignments, primary first.
        var me = await factory.CreateClientAs(subject, Roles.Requester).GetFromJsonAsync<MeDto>("/api/users/me", Json);
        Assert.Equal(user.Id, me!.Id);
        Assert.Collection(me.Assignments,
            a => { Assert.Equal(onCall.Id, a.PositionId); Assert.True(a.IsPrimary); },
            a => { Assert.Equal(engineer.Id, a.PositionId); Assert.False(a.IsPrimary); });
        Assert.Equal([Roles.Requester], me.Roles);
    }

    [Fact]
    public async Task EndPrimary_WhileOthersRemain_RequiresANewPrimary()
    {
        var user = await PreProvisionAsync(Unique("end").ToLowerInvariant());
        var department = await CreateDepartmentAsync(Unique("END"), null);
        var a = await AssignAsync(user.Id, (await CreatePositionAsync(department.Id, "Role A", 10, null)).Id, false);
        var b = await AssignAsync(user.Id, (await CreatePositionAsync(department.Id, "Role B", 10, null)).Id, false);

        var withoutNewPrimary = await _admin.PostAsJsonAsync($"/api/org/assignments/{a.Id}/end", new { });
        await AssertProblemAsync(withoutNewPrimary, HttpStatusCode.Conflict, "assignment.primary_required");

        var withNewPrimary = await _admin.PostAsJsonAsync($"/api/org/assignments/{a.Id}/end", new { newPrimaryAssignmentId = b.Id });
        Assert.Equal(HttpStatusCode.OK, withNewPrimary.StatusCode);

        var remaining = await _admin.GetFromJsonAsync<List<AssignmentDto>>($"/api/org/assignments?userId={user.Id}", Json);
        var only = Assert.Single(remaining!);
        Assert.Equal(b.Id, only.Id);
        Assert.True(only.IsPrimary);
    }

    [Fact]
    public async Task PreProvision_TheSameSubjectTwice_Returns409()
    {
        var subject = Unique("twice").ToLowerInvariant();
        await PreProvisionAsync(subject);

        var response = await _admin.PostAsJsonAsync("/api/users", new { externalSubjectId = subject, displayName = "Again" });

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "user.exists");
    }

    [Fact]
    public async Task Directory_ReportingChain_ListsManagersNearestFirst_IncludingVacantOnes()
    {
        var department = await CreateDepartmentAsync(Unique("DIR"), null);
        var head = await CreatePositionAsync(department.Id, "Head", 40, null);
        var manager = await CreatePositionAsync(department.Id, "Manager (vacant)", 30, head.Id);
        var engineer = await CreatePositionAsync(department.Id, "Engineer", 10, manager.Id);
        var headHolder = await PreProvisionAsync(Unique("head").ToLowerInvariant());
        await AssignAsync(headHolder.Id, head.Id, false);

        using var scope = factory.Services.CreateScope();
        var directory = scope.ServiceProvider.GetRequiredService<IOrganizationDirectory>();
        var chain = await directory.GetReportingChainAsync(engineer.Id);

        Assert.Collection(chain,
            p => { Assert.Equal(manager.Id, p.PositionId); Assert.True(p.IsVacant); },
            p => { Assert.Equal(head.Id, p.PositionId); Assert.Equal([headHolder.Id], p.HolderUserIds); });
    }

    /// <summary>Covers every IOrganizationDirectory method against real SQL (ISSUE-017: an untested one failed to translate).</summary>
    [Fact]
    public async Task Directory_AssignmentsHoldersAndAncestry_TranslateAndReturnTheRightData()
    {
        var parent = await CreateDepartmentAsync(Unique("DAP"), null);
        var child = await CreateDepartmentAsync(Unique("DAC"), parent.Id);
        var lead = await CreatePositionAsync(child.Id, "Lead", 20, null);
        var mentor = await CreatePositionAsync(child.Id, "Mentor", 15, null);
        var user = await PreProvisionAsync(Unique("dir").ToLowerInvariant());
        var primary = await AssignAsync(user.Id, lead.Id, false);
        var secondary = await AssignAsync(user.Id, mentor.Id, false);
        await _admin.PostAsJsonAsync($"/api/org/assignments/{secondary.Id}/end", new { });

        using var scope = factory.Services.CreateScope();
        var directory = scope.ServiceProvider.GetRequiredService<IOrganizationDirectory>();

        var active = await directory.GetActiveAssignmentsAsync(user.Id);
        var only = Assert.Single(active); // the ended one is excluded
        Assert.Equal((primary.Id, lead.Id, child.Id, true, true), (only.AssignmentId, only.PositionId, only.DepartmentId, only.IsPrimary, only.IsActive));

        var ended = await directory.GetAssignmentAsync(secondary.Id);
        Assert.False(ended!.IsActive);
        Assert.Null(await directory.GetAssignmentAsync(int.MaxValue));

        Assert.Equal([user.Id], await directory.GetActiveHoldersAsync(lead.Id));
        Assert.Empty(await directory.GetActiveHoldersAsync(mentor.Id));
        Assert.Equal([child.Id, parent.Id], await directory.GetDepartmentAncestryAsync(child.Id));

        Assert.Equal(new PositionInfo(lead.Id, "Lead", 20, child.Id, IsActive: true), await directory.GetPositionAsync(lead.Id));
        Assert.Null(await directory.GetPositionAsync(int.MaxValue));
        Assert.Equal(new DepartmentInfo(child.Id, child.Code, child.Name, parent.Id, IsActive: true), await directory.GetDepartmentAsync(child.Id));
        Assert.Null(await directory.GetDepartmentAsync(int.MaxValue));
    }

    /// <summary>A PUT with the version the test last saw: org edits need If-Match since P6-4b (428 without).</summary>
    private static Task<HttpResponseMessage> PutAsync(HttpClient client, string path, object body, string eTag)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, path) { Content = JsonContent.Create(body) };
        request.Headers.TryAddWithoutValidation("If-Match", eTag);
        return client.SendAsync(request);
    }

    private async Task<DepartmentDto> CreateDepartmentAsync(string code, int? parentId)
    {
        var response = await _admin.PostAsJsonAsync("/api/org/departments", new { code, name = $"Dept {code}", parentDepartmentId = parentId });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DepartmentDto>(Json))!;
    }

    private async Task<PositionDto> CreatePositionAsync(int departmentId, string title, int rank, int? reportsTo)
    {
        var response = await _admin.PostAsJsonAsync("/api/org/positions", new { departmentId, title, rank, reportsToPositionId = reportsTo });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PositionDto>(Json))!;
    }

    private async Task<UserDto> PreProvisionAsync(string subject)
    {
        var response = await _admin.PostAsJsonAsync("/api/users", new { externalSubjectId = subject, displayName = subject });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<UserDto>(Json))!;
    }

    private async Task<AssignmentDto> AssignAsync(Guid userId, int positionId, bool makePrimary)
    {
        var response = await _admin.PostAsJsonAsync("/api/org/assignments", new { userId, positionId, makePrimary });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AssignmentDto>(Json))!;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }
}
