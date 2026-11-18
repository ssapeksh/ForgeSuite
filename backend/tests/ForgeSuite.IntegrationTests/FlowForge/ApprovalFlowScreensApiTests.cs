using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.FlowForge.Api.Contracts;

namespace ForgeSuite.IntegrationTests.FlowForge;

/// <summary>
/// P6-5a: what Admin › Approval flows needs from the API. Each flow version and each rule says who saved it and who
/// changed it last (audit columns); a deactivated flow can be reactivated.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ApprovalFlowScreensApiTests(ForgeSuiteApiFactory factory)
{
    private const string FirstAdmin = "flows-admin-one";
    private const string SecondAdmin = "flows-admin-two";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    // Evaluation orders are unique among active rules in the shared database (ISSUE-086): this class owns 300,000+.
    private static int _order = 300_000;
    private static int NextOrder() => Interlocked.Increment(ref _order);

    private readonly HttpClient _first = factory.CreateClientAs(FirstAdmin, Roles.Admin);
    private readonly HttpClient _second = factory.CreateClientAs(SecondAdmin, Roles.Admin);

    private static string NewKey() => $"screens-{Guid.NewGuid():N}"[..24];

    [Fact]
    public async Task EachVersion_NamesWhoSavedIt_AndTheReplacedOneWhoReplacedIt()
    {
        var key = NewKey();
        var v1 = await CreateFlowAsync(_first, key);
        Assert.Equal((FirstAdmin, FirstAdmin), (v1.CreatedByName, v1.UpdatedByName));

        var edited = await PutAsync(_second, $"/api/approval-flows/{key}",
            new { name = "Two steps", steps = new object[] { Step("Manager", 1), Step("Manager's manager", 2) } }, v1.ETag);
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        var v2 = (await edited.Content.ReadFromJsonAsync<ApprovalFlowDto>(Json))!;
        Assert.Equal((2, SecondAdmin, SecondAdmin), (v2.Version, v2.CreatedByName, v2.UpdatedByName));

        var versions = (await _first.GetFromJsonAsync<List<ApprovalFlowDto>>($"/api/approval-flows/{key}/versions", Json))!;
        Assert.Equal([(2, true, SecondAdmin, SecondAdmin), (1, false, FirstAdmin, SecondAdmin)],
            versions.Select(v => (v.Version, v.IsCurrent, v.CreatedByName, v.UpdatedByName)));
        Assert.Contains((await _first.GetFromJsonAsync<List<ApprovalFlowDto>>("/api/approval-flows", Json))!,
            f => f.Key == key && f.Version == 2 && f.CreatedByName == SecondAdmin);
    }

    [Fact]
    public async Task TheSeededDefaultFlow_IsBySystem_WithNoName()
    {
        var versions = (await _first.GetFromJsonAsync<List<ApprovalFlowDto>>("/api/approval-flows/default/versions", Json))!;

        var seeded = Assert.Single(versions, v => v.Version == 1);
        Assert.Equal((Guid.Empty, (string?)null), (seeded.CreatedBy, seeded.CreatedByName));
    }

    [Fact]
    public async Task ADeactivatedFlow_IsReactivated_AndCanBeEditedAgain()
    {
        var key = NewKey();
        var flow = await CreateFlowAsync(_first, key);
        var deactivated = (await (await _first.PostAsync($"/api/approval-flows/{key}/deactivate", null)).Content
            .ReadFromJsonAsync<ApprovalFlowDto>(Json))!;
        Assert.False(deactivated.IsActive);
        await AssertProblemAsync(await PutAsync(_first, $"/api/approval-flows/{key}", new { name = "Edited", steps = new[] { Step("Manager", 1) } },
            deactivated.ETag), HttpStatusCode.Conflict, "flow.inactive");

        await AssertProblemAsync(await PostAsync(_first, $"/api/approval-flows/{key}/reactivate", flow.ETag), HttpStatusCode.PreconditionFailed,
            "concurrency.stale"); // the version from before the deactivation
        var reactivated = await PostAsync(_second, $"/api/approval-flows/{key}/reactivate", deactivated.ETag);
        Assert.Equal(HttpStatusCode.OK, reactivated.StatusCode);
        var back = (await reactivated.Content.ReadFromJsonAsync<ApprovalFlowDto>(Json))!;
        Assert.Equal((true, 1, SecondAdmin), (back.IsActive, back.Version, back.UpdatedByName)); // same version, no new one
        Assert.Equal(back.ETag, reactivated.Headers.ETag?.Tag);

        Assert.Equal(HttpStatusCode.OK,
            (await PutAsync(_first, $"/api/approval-flows/{key}", new { name = "Edited", steps = new[] { Step("Manager", 1) } }, back.ETag)).StatusCode);
    }

    [Fact]
    public async Task OnlyAdmins_Reactivate_AndUnknownFlowsAre404()
    {
        var requester = factory.CreateClientAs("flows-requester", Roles.Requester);

        Assert.Equal(HttpStatusCode.Forbidden, (await requester.PostAsync("/api/approval-flows/default/reactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _first.PostAsync($"/api/approval-flows/{NewKey()}/reactivate", null)).StatusCode);
    }

    [Fact]
    public async Task Rules_NameWhoCreatedThem_AndWhoChangedThemLast()
    {
        var key = NewKey();
        await CreateFlowAsync(_first, key);
        var body = new { name = "Screens rule", evaluationOrder = NextOrder(), flowKey = key };
        var created = await _first.PostAsJsonAsync("/api/approval-flow-rules", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var rule = (await created.Content.ReadFromJsonAsync<ApprovalFlowRuleDto>(Json))!;
        Assert.Equal((FirstAdmin, FirstAdmin), (rule.CreatedByName, rule.UpdatedByName));

        var renamed = await PutAsync(_second, $"/api/approval-flow-rules/{rule.Id}", body with { name = "Screens rule (renamed)" }, rule.ETag);
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);

        var listed = Assert.Single((await _first.GetFromJsonAsync<List<ApprovalFlowRuleDto>>("/api/approval-flow-rules", Json))!, r => r.Id == rule.Id);
        Assert.Equal(("Screens rule (renamed)", FirstAdmin, SecondAdmin), (listed.Name, listed.CreatedByName, listed.UpdatedByName));
        Assert.Equal(HttpStatusCode.OK, (await _first.PostAsync($"/api/approval-flow-rules/{rule.Id}/deactivate", null)).StatusCode); // frees the order
    }

    [Fact]
    public async Task ARule_IsReactivatedOnlyIfItsOrderIsFree_AndItsFlowAndDepartmentAreActive() // P6-5b
    {
        var key = NewKey();
        await CreateFlowAsync(_first, key);
        var order = NextOrder();
        var rule = await CreateRuleAsync(new { name = "Comes back", evaluationOrder = order, flowKey = key });
        var deactivated = await DeactivateRuleAsync(rule.Id);

        // Its order was taken while it was off.
        var taker = await CreateRuleAsync(new { name = "Took the order", evaluationOrder = order, flowKey = key });
        await AssertProblemAsync(await PostAsync(_first, $"/api/approval-flow-rules/{rule.Id}/reactivate", null), HttpStatusCode.Conflict,
            "flow_rule.order_taken");
        await DeactivateRuleAsync(taker.Id);

        await AssertProblemAsync(await PostAsync(_first, $"/api/approval-flow-rules/{rule.Id}/reactivate", rule.ETag), HttpStatusCode.PreconditionFailed,
            "concurrency.stale"); // the version from before the deactivation
        var back = await PostAsync(_second, $"/api/approval-flow-rules/{rule.Id}/reactivate", deactivated.ETag);
        Assert.Equal(HttpStatusCode.OK, back.StatusCode);
        var active = (await back.Content.ReadFromJsonAsync<ApprovalFlowRuleDto>(Json))!;
        Assert.Equal((true, FirstAdmin, SecondAdmin), (active.IsActive, active.CreatedByName, active.UpdatedByName));
        Assert.Equal(active.ETag, back.Headers.ETag?.Tag);
        await DeactivateRuleAsync(rule.Id); // frees the order
    }

    [Fact]
    public async Task ARule_PointingAtAnInactiveFlowOrDepartment_StaysOff()
    {
        var key = NewKey();
        await CreateFlowAsync(_first, key);
        var department = await _first.PostAsJsonAsync("/api/org/departments", new { code = $"RL-{Guid.NewGuid():N}"[..12].ToUpperInvariant(), name = "Rule unit" });
        Assert.Equal(HttpStatusCode.Created, department.StatusCode);
        var departmentId = (await department.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetInt32();

        var byFlow = await CreateRuleAsync(new { name = "Flow goes away", evaluationOrder = NextOrder(), flowKey = key });
        var byDepartment = await CreateRuleAsync(new { name = "Unit goes away", evaluationOrder = NextOrder(), flowKey = "default", departmentId });
        await DeactivateRuleAsync(byFlow.Id);
        await DeactivateRuleAsync(byDepartment.Id);
        Assert.Equal(HttpStatusCode.OK, (await _first.PostAsync($"/api/approval-flows/{key}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _first.PostAsync($"/api/org/departments/{departmentId}/deactivate", null)).StatusCode);

        await AssertProblemAsync(await PostAsync(_first, $"/api/approval-flow-rules/{byFlow.Id}/reactivate", null), HttpStatusCode.Conflict,
            "flow_rule.flow_inactive");
        await AssertProblemAsync(await PostAsync(_first, $"/api/approval-flow-rules/{byDepartment.Id}/reactivate", null), HttpStatusCode.Conflict,
            "flow_rule.department_inactive");

        Assert.Equal(HttpStatusCode.OK, (await _first.PostAsync($"/api/approval-flows/{key}/reactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(_first, $"/api/approval-flow-rules/{byFlow.Id}/reactivate", null)).StatusCode);
        await DeactivateRuleAsync(byFlow.Id);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await factory.CreateClientAs("rules-requester", Roles.Requester).PostAsync($"/api/approval-flow-rules/{byFlow.Id}/reactivate", null)).StatusCode);
    }

    // ---------- helpers ----------

    private async Task<ApprovalFlowRuleDto> CreateRuleAsync(object body)
    {
        var response = await _first.PostAsJsonAsync("/api/approval-flow-rules", body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<ApprovalFlowRuleDto>(Json))!;
    }

    private async Task<ApprovalFlowRuleDto> DeactivateRuleAsync(int id)
    {
        var response = await _first.PostAsync($"/api/approval-flow-rules/{id}/deactivate", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ApprovalFlowRuleDto>(Json))!;
    }

    private static object Step(string name, int levelsUp) => new { name, kind = "ReportingLine", levelsUp };

    private static async Task<ApprovalFlowDto> CreateFlowAsync(HttpClient admin, string key)
    {
        var response = await admin.PostAsJsonAsync("/api/approval-flows", new { key, name = "Screens flow", steps = new[] { Step("Manager", 1) } });
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<ApprovalFlowDto>(Json))!;
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, string path, object body, string eTag)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, path) { Content = JsonContent.Create(body) };
        request.Headers.TryAddWithoutValidation("If-Match", eTag);
        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (ifMatch is not null)
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        return client.SendAsync(request);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }
}
