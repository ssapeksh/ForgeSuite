using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.Modules.FlowForge.Api.Contracts;
using ForgeSuite.Modules.FlowForge.Domain;

namespace ForgeSuite.IntegrationTests.FlowForge;

/// <summary>
/// Configurable approval flows (ADR-010): flows, versions and the rules that choose them. Rules are global,
/// so every rule here is limited to its test's own department and can't route another test's requests.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ApprovalFlowConfigTests(ForgeSuiteApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    // Evaluation order is unique among active rules across the whole (shared) test database.
    private static int _nextOrder = 1000;
    private static int NextOrder() => Interlocked.Increment(ref _nextOrder);

    private static object ReportingLine(string name, int levelsUp) => new { name, kind = "ReportingLine", levelsUp };
    private static object UpToRank(string name, int minRank) => new { name, kind = "UpToRank", minRank };
    private static object Fixed(string name, int positionId) => new { name, kind = "FixedPosition", positionId };

    [Fact]
    public async Task DefaultFlow_IsSeededByTheMigration()
    {
        var client = factory.CreateClientAs("reader", "Requester");

        var flow = await client.GetFromJsonAsync<ApprovalFlowDto>("/api/approval-flows/default", Json);

        Assert.True(flow!.IsDefault);
        Assert.True(flow.IsActive);
        var step = Assert.Single(flow.Steps);
        Assert.Equal((ApproverKind.ReportingLine, 1), (step.Kind, step.LevelsUp!.Value));
    }

    [Fact]
    public async Task LargePurchase_GoesToTheManagerThenFinance_ASmallOneUsesTheDefault()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var financeDepartment = await org.AddDepartmentAsync("Finance", underThisDepartment: false);
        var financeHead = await org.AddPositionAsync("Head of Finance", 40, departmentId: financeDepartment);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        var bob = org.ClientFor(await org.PersonAsync("bob", org.TeamLead));
        var erin = org.ClientFor(await org.PersonAsync("erin", financeHead));

        var key = $"large-purchase-{org.Suffix}";
        await CreatedAsync<ApprovalFlowDto>(org.Admin.PostAsJsonAsync("/api/approval-flows", new
        {
            key, name = "Large purchases", steps = new[] { ReportingLine("Manager approval", 1), Fixed("Finance approval", financeHead) }
        }));
        await CreateRuleAsync(org, key, departmentId: org.DepartmentId, requestTypeCode: "PURCHASE", minAmount: 50_000m);

        var large = await SubmitAsync(alice, new { title = "Servers", description = "Two rack servers", requestTypeCode = "PURCHASE", amount = 85_000m });
        Assert.Equal((key, 1), (large.ApprovalFlowKey, large.ApprovalFlowVersion!.Value));
        Assert.Equal([(1, org.TeamLead, ApprovalStepStatus.Pending), (2, financeHead, ApprovalStepStatus.Waiting)],
            large.ApprovalSteps.Select(s => (s.StepNumber, s.ApproverPositionId, s.Status)));

        // Erin can't jump the queue: step 1 belongs to the Team Lead.
        await AssertProblemAsync(erin.PostAsync($"/api/requests/{large.Id}/approve", null), HttpStatusCode.Forbidden, "request.not_approver");

        var afterBob = await OkAsync<RequestResponseDto>(bob.PostAsync($"/api/requests/{large.Id}/approve", null));
        Assert.Equal(RequestStatus.PendingApproval, afterBob.Status);
        Assert.Equal(ApprovalStepStatus.Pending, afterBob.ApprovalSteps[1].Status);

        var afterErin = await OkAsync<RequestResponseDto>(erin.PostAsync($"/api/requests/{large.Id}/approve", null));
        Assert.Equal(RequestStatus.Approved, afterErin.Status);

        var small = await SubmitAsync(alice, new { title = "Mouse", description = "Wireless mouse", requestTypeCode = "PURCHASE", amount = 1_500m });
        Assert.Equal((ApprovalFlow.DefaultKey, org.TeamLead), (small.ApprovalFlowKey, Assert.Single(small.ApprovalSteps).ApproverPositionId));
    }

    [Fact]
    public async Task DepartmentRule_AlsoAppliesToItsSubDepartments()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var subDepartment = await org.AddDepartmentAsync("Infra", underThisDepartment: true);
        var infraEngineer = await org.AddPositionAsync("Infra Engineer", 10, reportsTo: org.TeamLead, departmentId: subDepartment);
        await org.PersonAsync("bob", org.TeamLead);
        await org.PersonAsync("carol", org.Manager);
        var alice = org.ClientFor(await org.PersonAsync("alice", infraEngineer));

        var key = $"senior-{org.Suffix}";
        await CreateFlowAsync(org, key, UpToRank("Senior approval", 30));
        await CreateRuleAsync(org, key, departmentId: org.DepartmentId);

        var submitted = await SubmitAsync(alice, new { title = "Switch", description = "Network switch" });

        Assert.Equal(subDepartment, submitted.DepartmentId);
        Assert.Equal((key, org.Manager), (submitted.ApprovalFlowKey, Assert.Single(submitted.ApprovalSteps).ApproverPositionId));
    }

    [Fact]
    public async Task FirstMatchingRule_InEvaluationOrder_Wins()
    {
        var org = await TestOrganization.CreateAsync(factory);
        await org.PersonAsync("bob", org.TeamLead);
        await org.PersonAsync("carol", org.Manager);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));

        var urgentKey = $"urgent-{org.Suffix}";
        var normalKey = $"normal-{org.Suffix}";
        await CreateFlowAsync(org, urgentKey, ReportingLine("Skip-level approval", 2));
        await CreateFlowAsync(org, normalKey, ReportingLine("Manager approval", 1));
        await CreateRuleAsync(org, urgentKey, departmentId: org.DepartmentId, priority: "Urgent");
        await CreateRuleAsync(org, normalKey, departmentId: org.DepartmentId); // later order, catches the rest

        var urgent = await SubmitAsync(alice, new { title = "Outage fix", description = "Replacement disk", priority = "Urgent" });
        var normal = await SubmitAsync(alice, new { title = "Notebook", description = "Paper notebooks" });

        Assert.Equal((urgentKey, org.Manager), (urgent.ApprovalFlowKey, urgent.ApprovalSteps[0].ApproverPositionId));
        Assert.Equal((normalKey, org.TeamLead), (normal.ApprovalFlowKey, normal.ApprovalSteps[0].ApproverPositionId));
    }

    [Fact]
    public async Task EditingAFlow_AddsAVersion_AndLeavesInFlightRequestsAlone()
    {
        var org = await TestOrganization.CreateAsync(factory);
        await org.PersonAsync("bob", org.TeamLead);
        await org.PersonAsync("carol", org.Manager);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        var key = $"editable-{org.Suffix}";
        var v1 = await CreateFlowAsync(org, key, ReportingLine("Manager approval", 1));
        await CreateRuleAsync(org, key, departmentId: org.DepartmentId);
        var before = await SubmitAsync(alice, new { title = "Before", description = "Submitted under v1" });

        var v2 = await OkAsync<ApprovalFlowDto>(org.Admin.PutAsync($"/api/approval-flows/{key}",
            new { name = "Senior approval", steps = new[] { UpToRank("Senior approval", 30) } }, v1.ETag));
        var after = await SubmitAsync(alice, new { title = "After", description = "Submitted under v2" });

        Assert.Equal(2, v2.Version);
        var reread = await alice.GetFromJsonAsync<RequestResponseDto>($"/api/requests/{before.Id}", Json);
        Assert.Equal((1, org.TeamLead), (reread!.ApprovalFlowVersion!.Value, reread.ApprovalSteps[0].ApproverPositionId));
        Assert.Equal((2, org.Manager), (after.ApprovalFlowVersion!.Value, after.ApprovalSteps[0].ApproverPositionId));

        var versions = await org.Admin.GetFromJsonAsync<List<ApprovalFlowDto>>($"/api/approval-flows/{key}/versions", Json);
        Assert.Equal([(2, true), (1, false)], versions!.Select(v => (v.Version, v.IsCurrent)));
    }

    [Fact]
    public async Task SameApproverOnTwoSteps_IsMergedIntoOneStep()
    {
        var org = await TestOrganization.CreateAsync(factory);
        await org.PersonAsync("bob", org.TeamLead);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        var key = $"dup-{org.Suffix}";
        await CreateFlowAsync(org, key, ReportingLine("Manager approval", 1), Fixed("Team lead sign-off", org.TeamLead));
        await CreateRuleAsync(org, key, departmentId: org.DepartmentId);

        var submitted = await SubmitAsync(alice, new { title = "Keyboard", description = "Mechanical keyboard" });

        var step = Assert.Single(submitted.ApprovalSteps);
        Assert.Equal(org.TeamLead, step.ApproverPositionId);
        Assert.Equal("Also covers 'Team lead sign-off' (same approver position).", step.Note);
    }

    [Fact]
    public async Task FlowAdmin_RejectsBadInput_AndProtectsFlowsInUse()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var requester = factory.CreateClientAs($"not-admin-{org.Suffix}", "Requester");
        var key = $"guarded-{org.Suffix}";
        var flow = new { key, name = "Guarded", steps = new[] { ReportingLine("Manager approval", 1) } };

        Assert.Equal(HttpStatusCode.Forbidden, (await requester.PostAsJsonAsync("/api/approval-flows", flow)).StatusCode);
        await AssertProblemAsync(org.Admin.PostAsJsonAsync("/api/approval-flows",
            new { key, name = "Bad", steps = new[] { new { name = "Mixed", kind = "ReportingLine", levelsUp = 1, positionId = 5 } } }),
            HttpStatusCode.BadRequest, "flow.step_parameters");
        await AssertProblemAsync(org.Admin.PostAsJsonAsync("/api/approval-flows",
            new { key, name = "Bad", steps = new[] { Fixed("Nobody", int.MaxValue) } }), HttpStatusCode.BadRequest, "flow.position_unknown");
        Assert.Equal(HttpStatusCode.BadRequest, (await org.Admin.PostAsJsonAsync("/api/approval-flows",
            new { key, name = "Bad", steps = new[] { new { name = "No kind" } } })).StatusCode);

        await CreatedAsync<ApprovalFlowDto>(org.Admin.PostAsJsonAsync("/api/approval-flows", flow));
        await AssertProblemAsync(org.Admin.PostAsJsonAsync("/api/approval-flows", flow), HttpStatusCode.Conflict, "flow.key_taken");
        Assert.Equal(HttpStatusCode.NotFound, (await org.Admin.GetAsync($"/api/approval-flows/missing-{org.Suffix}")).StatusCode);

        var rule = await CreateRuleAsync(org, key, departmentId: org.DepartmentId);
        await AssertProblemAsync(org.Admin.PostAsJsonAsync("/api/approval-flow-rules",
            new { name = "Same order", evaluationOrder = rule.EvaluationOrder, flowKey = key }), HttpStatusCode.Conflict, "flow_rule.order_taken");
        await AssertProblemAsync(org.Admin.PostAsJsonAsync("/api/approval-flow-rules",
            new { name = "No such flow", evaluationOrder = NextOrder(), flowKey = $"nope-{org.Suffix}" }), HttpStatusCode.BadRequest, "flow_rule.flow_unknown");
        await AssertProblemAsync(org.Admin.PostAsJsonAsync("/api/approval-flow-rules",
            new { name = "No such department", evaluationOrder = NextOrder(), flowKey = key, departmentId = int.MaxValue }),
            HttpStatusCode.BadRequest, "flow_rule.department_unknown");

        await AssertProblemAsync(org.Admin.PostAsync("/api/approval-flows/default/deactivate", null), HttpStatusCode.Conflict, "flow.default_required");
        await AssertProblemAsync(org.Admin.PostAsync($"/api/approval-flows/{key}/deactivate", null), HttpStatusCode.Conflict, "flow.in_use");

        var deactivatedRule = await OkAsync<ApprovalFlowRuleDto>(org.Admin.PostAsync($"/api/approval-flow-rules/{rule.Id}/deactivate", null));
        Assert.False(deactivatedRule.IsActive);
        var deactivatedFlow = await OkAsync<ApprovalFlowDto>(org.Admin.PostAsync($"/api/approval-flows/{key}/deactivate", null));
        Assert.False(deactivatedFlow.IsActive);
        await AssertProblemAsync(org.Admin.PostAsJsonAsync("/api/approval-flow-rules",
            new { name = "To an inactive flow", evaluationOrder = NextOrder(), flowKey = key }), HttpStatusCode.Conflict, "flow_rule.flow_inactive");
    }

    [Fact]
    public async Task Rules_AreListedInEvaluationOrder_AndCanBeUpdated()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var key = $"listed-{org.Suffix}";
        await CreateFlowAsync(org, key, ReportingLine("Manager approval", 1));
        var later = await CreateRuleAsync(org, key, departmentId: org.DepartmentId);
        var earlier = await CreateRuleAsync(org, key, departmentId: org.DepartmentId, requestTypeCode: "access");

        var updated = await OkAsync<ApprovalFlowRuleDto>(org.Admin.PutAsync($"/api/approval-flow-rules/{earlier.Id}",
            new { name = "Access requests first", evaluationOrder = later.EvaluationOrder - 500, flowKey = key, departmentId = org.DepartmentId, requestTypeCode = "ACCESS" },
            earlier.ETag));
        var rules = (await org.Admin.GetFromJsonAsync<List<ApprovalFlowRuleDto>>("/api/approval-flow-rules", Json))!;

        Assert.Equal(("Access requests first", "ACCESS"), (updated.Name, updated.RequestTypeCode));
        var mine = rules.Where(r => r.FlowKey == key).Select(r => r.Id).ToList();
        Assert.Equal([earlier.Id, later.Id], mine);
        Assert.Equal(rules.Select(r => r.EvaluationOrder).Order(), rules.Select(r => r.EvaluationOrder));
    }

    private static Task<ApprovalFlowDto> CreateFlowAsync(TestOrganization org, string key, params object[] steps) =>
        CreatedAsync<ApprovalFlowDto>(org.Admin.PostAsJsonAsync("/api/approval-flows", new { key, name = $"Flow {key}", steps }));

    private static Task<ApprovalFlowRuleDto> CreateRuleAsync(TestOrganization org, string flowKey, int? departmentId = null,
        string? requestTypeCode = null, decimal? minAmount = null, string? priority = null) =>
        CreatedAsync<ApprovalFlowRuleDto>(org.Admin.PostAsJsonAsync("/api/approval-flow-rules", new
        {
            name = $"Rule for {flowKey}", evaluationOrder = NextOrder(), flowKey, departmentId, requestTypeCode, minAmount, priority
        }));

    private static async Task<RequestResponseDto> SubmitAsync(HttpClient client, object body)
    {
        var draft = await CreatedAsync<RequestResponseDto>(client.PostAsJsonAsync("/api/requests", body));
        return await OkAsync<RequestResponseDto>(client.PostAsync($"/api/requests/{draft.Id}/submit", null));
    }

    private static async Task<T> CreatedAsync<T>(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"→ {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task<T> OkAsync<T>(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"→ {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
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
