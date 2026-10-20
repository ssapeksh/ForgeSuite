using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.Modules.FlowForge.Api.Contracts;
using ForgeSuite.Modules.FlowForge.Domain;
using ForgeSuite.Modules.FlowForge.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace ForgeSuite.IntegrationTests.FlowForge;

/// <summary>Slice D: the request timeline, decision comments, SubmittedAtUtc and the 200-character title (ISSUE-005).</summary>
[Collection(ApiCollection.Name)]
public sealed class RequestHistoryTests(ForgeSuiteApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    [Fact]
    public async Task TwoStepRequest_TimelineTellsTheWholeStory_InOrder()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var finance = await org.AddDepartmentAsync("Finance", underThisDepartment: false);
        var financeHead = await org.AddPositionAsync("Head of Finance", 40, departmentId: finance);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        var bob = org.ClientFor(await org.PersonAsync("bob", org.TeamLead));
        var erin = org.ClientFor(await org.PersonAsync("erin", financeHead));
        var key = $"hist-{org.Suffix}";
        await CreatedAsync<ApprovalFlowDto>(org.Admin.PostAsJsonAsync("/api/approval-flows", new
        {
            key, name = "Two steps",
            steps = new object[]
            {
                new { name = "Manager approval", kind = "ReportingLine", levelsUp = 1 },
                new { name = "Finance approval", kind = "FixedPosition", positionId = financeHead },
            }
        }));
        await CreatedAsync<ApprovalFlowRuleDto>(org.Admin.PostAsJsonAsync("/api/approval-flow-rules",
            new { name = "History test", evaluationOrder = 70_000 + Random.Shared.Next(10_000), flowKey = key, departmentId = org.DepartmentId }));

        var draft = await CreatedAsync<RequestResponseDto>(alice.PostAsJsonAsync("/api/requests", new { title = "Servers", description = "Two rack servers" }));
        var edited = await OkAsync(alice.PutAsync($"/api/requests/{draft.Id}", new { title = "Servers (2U)", description = "Two rack servers" }, draft.ETag));
        var submitted = await OkAsync(alice.PostAsync($"/api/requests/{draft.Id}/submit", edited.ETag));
        await OkAsync(bob.PostAsJsonAsync($"/api/requests/{draft.Id}/approve", new { comment = "Needed for the lab" }));
        var rejected = await OkAsync(erin.PostAsJsonAsync($"/api/requests/{draft.Id}/reject", new { comment = "Not in this year's budget" }));

        Assert.NotNull(submitted.SubmittedAtUtc);
        Assert.Equal(["Needed for the lab", "Not in this year's budget"], rejected.ApprovalSteps.Select(s => s.Comment));

        var history = (await alice.GetFromJsonAsync<List<RequestHistoryEntryDto>>($"/api/requests/{draft.Id}/history", Json))!;
        Assert.Equal(
            [
                (RequestAction.Created, (RequestStatus?)null, RequestStatus.Draft, (int?)null),
                (RequestAction.Updated, RequestStatus.Draft, RequestStatus.Draft, null),
                (RequestAction.Submitted, RequestStatus.Draft, RequestStatus.PendingApproval, null),
                (RequestAction.StepApproved, RequestStatus.PendingApproval, RequestStatus.PendingApproval, 1),
                (RequestAction.Rejected, RequestStatus.PendingApproval, RequestStatus.Rejected, 2),
            ],
            history.Select(h => (h.Action, h.FromStatus, h.ToStatus, h.StepNumber)));
        Assert.Equal($"Routed by flow '{key}' v1: 2 step(s).", history[2].Details);
        Assert.Equal(["Needed for the lab", "Not in this year's budget"], history.Skip(3).Select(h => h.Comment));
        Assert.Single(history.Take(3).Select(h => h.ActorId).Distinct());              // alice did the first three
        Assert.Equal(3, history.Select(h => h.ActorId).Distinct().Count());         // alice, bob, erin
    }

    [Theory]
    [InlineData(null)]            // no body at all
    [InlineData("{}")]
    [InlineData("{\"comment\":\"   \"}")]
    public async Task Reject_WithoutAComment_Is400_WithACode_AndNothingChanges(string? body)
    {
        var org = await TestOrganization.CreateAsync(factory);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        var bob = org.ClientFor(await org.PersonAsync("bob", org.TeamLead));
        var draft = await CreatedAsync<RequestResponseDto>(alice.PostAsJsonAsync("/api/requests", new { title = "Desk", description = "Standing desk" }));
        await OkAsync(alice.PostAsync($"/api/requests/{draft.Id}/submit", null));

        var content = body is null ? null : new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        var response = await bob.PostAsync($"/api/requests/{draft.Id}/reject", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("request.comment_required", problem.RootElement.GetProperty("code").GetString());
        var current = await alice.GetFromJsonAsync<RequestResponseDto>($"/api/requests/{draft.Id}", Json);
        Assert.Equal(RequestStatus.PendingApproval, current!.Status);
    }

    [Fact]
    public async Task History_OfAnUnknownRequest_Is404()
    {
        var client = factory.CreateClientAs($"hist-{Guid.NewGuid():N}", "Requester");

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/requests/{Guid.NewGuid()}/history")).StatusCode);
    }

    [Fact]
    public async Task Title_UpTo200Characters_IsAccepted_201IsNot()
    {
        var client = factory.CreateClientAs($"title-{Guid.NewGuid():N}", "Requester");

        var longest = await client.PostAsJsonAsync("/api/requests", new { title = new string('t', BusinessRequest.TitleMaxLength), description = "Longest title" });
        var tooLong = await client.PostAsJsonAsync("/api/requests", new { title = new string('t', BusinessRequest.TitleMaxLength + 1), description = "One too many" });

        Assert.Equal(HttpStatusCode.Created, longest.StatusCode);
        Assert.Equal(200, (await longest.Content.ReadFromJsonAsync<RequestResponseDto>(Json))!.Title.Length); // stored in full
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    /// <summary>
    /// The AddRequestHistory migration backfills what existing rows prove. Runs on its own throwaway database:
    /// migrate to the migration before it, insert B1/B2-era rows, then migrate to the latest.
    /// </summary>
    [Fact]
    public async Task Migration_BackfillsCreatedAndDecisions_ForExistingRequests()
    {
        var connectionString = new SqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable("FORGESUITE_TEST_SQLSERVER") ?? @"Server=(localdb)\MSSQLLocalDB;Trusted_Connection=True;TrustServerCertificate=True")
        {
            InitialCatalog = $"ForgeSuite_Tests_Backfill_{Guid.NewGuid():N}"
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<FlowForgeDbContext>()
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable(HistoryRepository.DefaultTableName, FlowForgeDbContext.Schema))
            .Options;
        await using var db = new FlowForgeDbContext(options);
        var migrator = db.GetService<IMigrator>();

        try
        {
            await migrator.MigrateAsync("AddRowVersions");
            Guid creator = Guid.NewGuid(), lead = Guid.NewGuid(), head = Guid.NewGuid();
            Guid approved = Guid.NewGuid(), rejected = Guid.NewGuid(), draft = Guid.NewGuid();
            var t0 = new DateTimeOffset(2026, 10, 19, 9, 0, 0, TimeSpan.Zero);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO flowforge.BusinessRequests (Id, Title, Description, Status, CreatedBy, CreatedAtUtc, UpdatedAtUtc, ApprovalFlowKey, ApprovalFlowVersion)
                VALUES ({approved}, 'Approved one', 'Two steps', 'Approved', {creator}, {t0}, {t0.AddHours(3)}, 'default', 1),
                       ({rejected}, 'Rejected one', 'Rejected at step 1', 'Rejected', {creator}, {t0}, {t0.AddHours(1)}, 'default', 1),
                       ({draft}, 'Still a draft', 'Never submitted', 'Draft', {creator}, {t0}, {t0}, NULL, NULL);
                INSERT INTO flowforge.RequestApprovalSteps (BusinessRequestId, StepNumber, Name, ApproverPositionId, Status, DecidedBy, DecidedAtUtc)
                VALUES ({approved}, 1, 'Manager', 20, 'Approved', {lead}, {t0.AddHours(2)}),
                       ({approved}, 2, 'Finance', 40, 'Approved', {head}, {t0.AddHours(3)}),
                       ({rejected}, 1, 'Manager', 20, 'Rejected', {lead}, {t0.AddHours(1)}),
                       ({rejected}, 2, 'Finance', 40, 'Skipped', NULL, NULL);
                """);

            await migrator.MigrateAsync();

            var rows = await db.RequestHistory.AsNoTracking().OrderBy(h => h.OccurredAtUtc).ThenBy(h => h.Id).ToListAsync();
            Assert.Equal(
                [(RequestAction.Created, (int?)null, creator), (RequestAction.StepApproved, 1, lead), (RequestAction.Approved, 2, head)],
                rows.Where(h => h.BusinessRequestId == approved).Select(h => (h.Action, h.StepNumber, h.ActorId)));
            Assert.Equal(
                [(RequestAction.Created, RequestStatus.Draft), (RequestAction.Rejected, RequestStatus.Rejected)],
                rows.Where(h => h.BusinessRequestId == rejected).Select(h => (h.Action, h.ToStatus)));
            Assert.Equal([RequestAction.Created], rows.Where(h => h.BusinessRequestId == draft).Select(h => h.Action));
            Assert.All(rows, h => Assert.Equal("Backfilled by migration", h.Details));
            Assert.DoesNotContain(rows, h => h.Action == RequestAction.Submitted); // never invented
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    private static async Task<T> CreatedAsync<T>(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"→ {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task<RequestResponseDto> OkAsync(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"→ {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<RequestResponseDto>(Json))!;
    }
}
