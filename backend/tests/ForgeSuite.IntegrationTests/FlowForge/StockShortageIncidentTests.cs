using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Contracts.Incidents;
using ForgeSuite.Modules.FlowForge.Api.Contracts;
using ForgeSuite.Modules.FlowForge.Application;
using ForgeSuite.Modules.IncidentHub.Api.Contracts;
using ForgeSuite.Modules.IncidentHub.Domain;
using ForgeSuite.Modules.IncidentHub.Infrastructure.Persistence;
using ForgeSuite.Modules.StockPilot.Api.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ForgeSuite.IntegrationTests.FlowForge;

/// <summary>
/// Phase 5 · P5-3 (ADR-008 decisions 6a/7a): a stock shortage that blocks a final approval becomes an Inventory incident,
/// reported by the approver; a retry while it's open adds a comment; if IncidentHub can't take it, the approver still
/// gets the shortage 409.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class StockShortageIncidentTests(ForgeSuiteApiFactory factory)
{
    private const int Each = 1;
    private const int InventoryCategoryId = 3; // "INV", seeded by IncidentHub's migration
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _operator = factory.CreateClientAs("shortage-operator", Roles.Requester, Roles.InventoryOperator);
    private readonly HttpClient _admin = factory.CreateClientAs("shortage-admin", Roles.Admin);

    private static string Token() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    [Fact]
    public async Task AShortage_OpensAnInventoryIncident_ReportedByTheApprover_WithItsSla()
    {
        var (alice, bob, bobSubject) = await PeopleAsync();
        var (cable, pune) = (await ProductAsync(), await WarehouseAsync());
        await ReceiveAsync(cable.Id, pune.Id, 5);
        var request = await SubmittedAsync(alice, "Normal", (cable.Id, pune.Id, 8));

        var (problem, incident) = await RefusedAsync(bob, request.Id);

        Assert.True(incident.GetProperty("created").GetBoolean());
        var number = incident.GetProperty("number").GetString()!;
        Assert.StartsWith(Incident.NumberPrefix, number);
        Assert.EndsWith($"Reported as {number}.", problem.GetProperty("detail").GetString());

        // The approver reported it, so they can see it (ADR-017 visibility), with everything support needs.
        var stored = await IncidentAsync(bob, incident.GetProperty("id").GetGuid());
        Assert.Equal((number, InventoryCategoryId, IncidentPriority.P3Medium, IncidentStatus.New),
            (stored.Number, stored.CategoryId, stored.Priority, stored.Status));
        Assert.Equal((DecideRequest.StockSourceType, request.Id.ToString("D")), (stored.SourceModule, stored.SourceReference));
        Assert.Equal(await UserIdAsync(bobSubject), stored.ReportedBy);
        Assert.Equal($"Stock shortage: {request.Title}", stored.Title);
        Assert.Contains($"line 1: {cable.Sku} at {pune.Code}, 5 of 8 available", stored.Description);
        Assert.NotNull(stored.ResponseDueAtUtc); // the INV/P3 SLA policy applies like for any incident
    }

    [Fact]
    public async Task ARetryWhileOpen_AddsAComment_OnceClosed_TheNextShortageOpensANewIncident()
    {
        var (alice, bob, _) = await PeopleAsync();
        var (cable, pune) = (await ProductAsync(), await WarehouseAsync());
        var request = await SubmittedAsync(alice, "Normal", (cable.Id, pune.Id, 2));

        var (_, first) = await RefusedAsync(bob, request.Id);
        var (_, again) = await RefusedAsync(bob, request.Id);

        var id = first.GetProperty("id").GetGuid();
        Assert.Equal((id, false), (again.GetProperty("id").GetGuid(), again.GetProperty("created").GetBoolean()));
        var comment = Assert.Single(await CommentsAsync(id));
        Assert.Contains("couldn't be approved: not enough stock", comment.Body);

        await CloseAsync(id); // support finished with it
        var (_, afterClose) = await RefusedAsync(bob, request.Id);

        Assert.True(afterClose.GetProperty("created").GetBoolean());
        Assert.NotEqual(id, afterClose.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task ThePriorityFollowsTheRequest_UrgentIsP2_LowIsP4()
    {
        var (alice, bob, _) = await PeopleAsync();
        var (cable, pune) = (await ProductAsync(), await WarehouseAsync());
        var urgent = await SubmittedAsync(alice, "Urgent", (cable.Id, pune.Id, 1));
        var low = await SubmittedAsync(alice, "Low", (cable.Id, pune.Id, 1));

        var (_, urgentIncident) = await RefusedAsync(bob, urgent.Id);
        var (_, lowIncident) = await RefusedAsync(bob, low.Id);

        Assert.Equal(IncidentPriority.P2High, (await IncidentAsync(_admin, urgentIncident.GetProperty("id").GetGuid())).Priority);
        Assert.Equal(IncidentPriority.P4Low, (await IncidentAsync(_admin, lowIncident.GetProperty("id").GetGuid())).Priority);
    }

    [Fact]
    public async Task FourReportsAtOnce_ForOneSource_OpenOneIncident_AndTheRestAreComments()
    {
        var source = Guid.NewGuid();
        var reporter = Guid.NewGuid();

        var results = await Task.WhenAll(Enumerable.Range(1, 4).Select(async i =>
        {
            using var scope = factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<IIncidentReporter>().ReportForSourceAsync(new IncidentReport(
                DecideRequest.StockSourceType, source, DecideRequest.InventoryCategoryCode, ReportedPriority.Medium,
                "Stock shortage: race", $"Attempt {i}", reporter));
        }));

        Assert.Single(results.Select(r => r.IncidentId).Distinct());
        Assert.Equal(1, results.Count(r => r.Created));
        Assert.Equal(3, (await CommentsAsync(results[0].IncidentId)).Count);
    }

    [Fact]
    public async Task WhenIncidentHubCantTakeIt_TheApproverStillGetsTheShortage_AndTheFailureIsLogged()
    {
        var (alice, _, bobSubject) = await PeopleAsync();
        var (cable, pune) = (await ProductAsync(), await WarehouseAsync());
        var request = await SubmittedAsync(alice, "Normal", (cable.Id, pune.Id, 2));
        var logs = new CapturingLoggerProvider();
        await using var host = factory.WithWebHostBuilder(builder => builder
            .ConfigureLogging(l => l.AddProvider(logs))
            .ConfigureTestServices(services => services.AddScoped<IIncidentReporter, BrokenReporter>()));
        using var bob = host.CreateClient();
        bob.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Tokens.Create(bobSubject, Roles.Requester));

        var problem = await ProblemAsync(await bob.PostAsync($"/api/requests/{request.Id}/approve", null), HttpStatusCode.Conflict, "request.stock_unavailable");

        Assert.Equal(JsonValueKind.Null, problem.GetProperty("incident").ValueKind);
        Assert.Single(problem.GetProperty("shortages").EnumerateArray());
        var line = Assert.Single(logs.Lines, l => l.StartsWith("Error ", StringComparison.Ordinal) && l.Contains(request.Id.ToString(), StringComparison.Ordinal));
        Assert.Contains("IncidentHub is down (test)", line); // with the exception, for whoever is on call
    }

    [Fact]
    public async Task AnApprovalWithEnoughStock_ReportsNothing()
    {
        var (alice, bob, _) = await PeopleAsync();
        var (cable, pune) = (await ProductAsync(), await WarehouseAsync());
        await ReceiveAsync(cable.Id, pune.Id, 5);
        var request = await SubmittedAsync(alice, "Normal", (cable.Id, pune.Id, 5));

        Assert.Equal(HttpStatusCode.OK, (await bob.PostAsync($"/api/requests/{request.Id}/approve", null)).StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IncidentHubDbContext>();
        Assert.False(await db.Incidents.AnyAsync(x => x.SourceReference == request.Id.ToString("D")));
    }

    // ---------- helpers ----------

    private sealed class BrokenReporter : IIncidentReporter
    {
        public Task<IncidentReportResult> ReportForSourceAsync(IncidentReport report, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("IncidentHub is down (test)");
    }

    private async Task<(HttpClient Alice, HttpClient Bob, string BobSubject)> PeopleAsync()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        var bobSubject = await org.PersonAsync("bob", org.TeamLead);
        return (alice, org.ClientFor(bobSubject), bobSubject);
    }

    private static async Task<RequestResponseDto> SubmittedAsync(HttpClient requester, string priority, params (Guid Product, Guid Warehouse, decimal Quantity)[] lines)
    {
        var created = await requester.PostAsJsonAsync("/api/requests", new
        {
            title = $"Parts {Token()}", description = "Parts for the repair.", requestTypeCode = "STOCK", priority,
            lines = lines.Select(l => new { productId = l.Product, warehouseId = l.Warehouse, quantity = l.Quantity }),
        });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var draft = (await created.Content.ReadFromJsonAsync<RequestResponseDto>(Json))!;
        var submitted = await requester.PostAsync($"/api/requests/{draft.Id}/submit", null);
        Assert.True(submitted.StatusCode == HttpStatusCode.OK, await submitted.Content.ReadAsStringAsync());
        return (await submitted.Content.ReadFromJsonAsync<RequestResponseDto>(Json))!;
    }

    /// <summary>Approves, expects the shortage 409, returns its body and its (non-null) incident.</summary>
    private static async Task<(JsonElement Problem, JsonElement Incident)> RefusedAsync(HttpClient approver, Guid requestId)
    {
        var problem = await ProblemAsync(await approver.PostAsync($"/api/requests/{requestId}/approve", null), HttpStatusCode.Conflict, "request.stock_unavailable");
        var incident = problem.GetProperty("incident");
        Assert.Equal(JsonValueKind.Object, incident.ValueKind);
        return (problem, incident);
    }

    private static async Task<IncidentDto> IncidentAsync(HttpClient client, Guid id)
    {
        var response = await client.GetAsync($"/api/incidents/{id}");
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<IncidentDto>(Json))!;
    }

    private async Task<IReadOnlyList<IncidentCommentDto>> CommentsAsync(Guid incidentId) =>
        (await _admin.GetFromJsonAsync<List<IncidentCommentDto>>($"/api/incidents/{incidentId}/comments", Json))!;

    private async Task CloseAsync(Guid incidentId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IncidentHubDbContext>();
        Assert.Equal(1, await db.Incidents.Where(x => x.Id == incidentId).ExecuteUpdateAsync(x => x
            .SetProperty(i => i.Status, IncidentStatus.Closed)
            .SetProperty(i => i.ClosedAtUtc, DateTimeOffset.UtcNow)));
    }

    private async Task<Guid> UserIdAsync(string subject)
    {
        var me = await factory.CreateClientAs(subject, Roles.Requester).GetFromJsonAsync<JsonElement>("/api/users/me");
        return me.GetProperty("id").GetGuid();
    }

    private async Task<ProductDto> ProductAsync()
    {
        var sku = $"SI-{Token()}";
        var response = await _operator.PostAsJsonAsync("/api/products", new { sku, name = $"Item {sku}", categoryId = 1, unitOfMeasureId = Each, reorderThreshold = 0 });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ProductDto>(Json))!;
    }

    private async Task<WarehouseDto> WarehouseAsync()
    {
        var response = await _operator.PostAsJsonAsync("/api/warehouses", new { code = $"W-{Token()}", name = "Test warehouse" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<WarehouseDto>(Json))!;
    }

    private async Task ReceiveAsync(Guid productId, Guid warehouseId, decimal quantity)
    {
        var response = await _operator.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/inventory/receipts")
        {
            Content = JsonContent.Create(new { productId, warehouseId, quantity }),
            Headers = { { "Idempotency-Key", Guid.NewGuid().ToString() } },
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"expected {(int)status}, got {(int)response.StatusCode}: {body}");
        var json = JsonDocument.Parse(body).RootElement.Clone();
        Assert.Equal(code, json.GetProperty("code").GetString());
        return json;
    }
}
