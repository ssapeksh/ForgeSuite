using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.Modules.FlowForge.Api.Contracts;
using ForgeSuite.Modules.FlowForge.Domain;
using ForgeSuite.Modules.IncidentHub.Api.Contracts;
using ForgeSuite.Modules.IncidentHub.Domain;
using ForgeSuite.Modules.StockPilot.Api.Contracts;
using ForgeSuite.Modules.StockPilot.Domain;

namespace ForgeSuite.IntegrationTests.CrossModule;

/// <summary>
/// Phase 5 end to end (ADR-008), through the HTTP API only, across FlowForge, StockPilot and IncidentHub: a stock request
/// is refused for a shortage and reported as an incident, stock arrives, the approval holds the stock, and the warehouse
/// takes it out. The same story as steps 90–99 of ForgeSuite.Api.http.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class StockRequestStoryTests(ForgeSuiteApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    [Fact]
    public async Task FromShortageToIncident_ThenStock_ThenApproval_ThenTheWarehouseTakesItOut()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        var bob = org.ClientFor(await org.PersonAsync("bob", org.TeamLead));
        var grace = factory.CreateClientAs($"story-operator-{org.Suffix}", Roles.Requester, Roles.InventoryOperator);
        var admin = factory.CreateClientAs($"story-admin-{org.Suffix}", Roles.Admin);

        // 1. The warehouse: bolts and cable in Pune, but only 2 m of cable.
        var bolts = await PostAsync<ProductDto>(grace, "/api/products", new { sku = $"BLT-{org.Suffix}", name = "M8 bolt", categoryId = 1, unitOfMeasureId = 1, reorderThreshold = 0 });
        var cable = await PostAsync<ProductDto>(grace, "/api/products", new { sku = $"CBL-{org.Suffix}", name = "Cable", categoryId = 1, unitOfMeasureId = 1, reorderThreshold = 0 });
        var pune = await PostAsync<WarehouseDto>(grace, "/api/warehouses", new { code = $"PN-{org.Suffix}"[..Math.Min(16, 3 + org.Suffix.Length)], name = "Pune" });
        await StockCommandAsync(grace, "/api/inventory/receipts", new { productId = bolts.Id, warehouseId = pune.Id, quantity = 10 });
        await StockCommandAsync(grace, "/api/inventory/receipts", new { productId = cable.Id, warehouseId = pune.Id, quantity = 2 });

        // 2. Alice asks for 6 bolts and 4 m of cable, and submits; it goes to Bob.
        var draft = await PostAsync<RequestResponseDto>(alice, "/api/requests", new
        {
            title = "Repair line 3", description = "Bolts and cable for the conveyor.", requestTypeCode = "STOCK", priority = "High",
            lines = new[] { new { productId = bolts.Id, warehouseId = pune.Id, quantity = 6m }, new { productId = cable.Id, warehouseId = pune.Id, quantity = 4m } },
        });
        Assert.Equal([bolts.Sku, cable.Sku], (await GetAsync<List<RequestLineDto>>(alice, $"/api/requests/{draft.Id}/lines")).Select(l => l.Sku));
        await PostAsync<RequestResponseDto>(alice, $"/api/requests/{draft.Id}/submit", null, HttpStatusCode.OK);

        // 3. Bob approves: not enough cable. Nothing is held, and the shortage is now an incident.
        var refused = await bob.PostAsync($"/api/requests/{draft.Id}/approve", null);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("request.stock_unavailable", problem.GetProperty("code").GetString());
        var shortage = Assert.Single(problem.GetProperty("shortages").EnumerateArray());
        Assert.Equal((2, 2m), (shortage.GetProperty("lineNumber").GetInt32(), shortage.GetProperty("available").GetDecimal()));
        var incidentId = problem.GetProperty("incident").GetProperty("id").GetGuid();

        var incident = await GetAsync<IncidentDto>(admin, $"/api/incidents/{incidentId}");
        Assert.Equal((IncidentPriority.P2High, IncidentStatus.New, draft.Id.ToString("D")), (incident.Priority, incident.Status, incident.SourceReference));
        Assert.Equal(RequestStatus.PendingApproval, (await GetAsync<RequestResponseDto>(alice, $"/api/requests/{draft.Id}")).Status);
        Assert.Equal((10m, 0m), await BalanceAsync(grace, bolts.Id, pune.Id));

        // 4. Cable arrives; Bob approves again: everything is held for the request.
        await StockCommandAsync(grace, "/api/inventory/receipts", new { productId = cable.Id, warehouseId = pune.Id, quantity = 3 });
        var approved = await PostAsync<RequestResponseDto>(bob, $"/api/requests/{draft.Id}/approve", null, HttpStatusCode.OK);
        Assert.Equal(RequestStatus.Approved, approved.Status);
        Assert.Equal((10m, 6m), await BalanceAsync(grace, bolts.Id, pune.Id));
        Assert.Equal((5m, 4m), await BalanceAsync(grace, cable.Id, pune.Id));

        // 5. The warehouse finds the request's holds and takes the stock out.
        var holds = (await GetAsync<PagedResult<StockReservationDto>>(grace, $"/api/inventory/reservations?sourceId={draft.Id}&status=Active")).Items;
        Assert.Equal(2, holds.Count);
        Assert.Equal(holds.Select(h => (Guid?)h.Id).Order(), (await GetAsync<List<RequestLineDto>>(alice, $"/api/requests/{draft.Id}/lines")).Select(l => l.ReservationId).Order());
        foreach (var hold in holds)
            await StockCommandAsync(grace, $"/api/inventory/reservations/{hold.Id}/consume", body: null, HttpStatusCode.OK);

        Assert.Equal((4m, 0m), await BalanceAsync(grace, bolts.Id, pune.Id));
        Assert.Equal((1m, 0m), await BalanceAsync(grace, cable.Id, pune.Id));
        Assert.All((await GetAsync<PagedResult<StockReservationDto>>(grace, $"/api/inventory/reservations?sourceId={draft.Id}")).Items,
            h => Assert.Equal(ReservationStatus.Consumed, h.Status));

        // The request's story, in its own words.
        var story = (await GetAsync<List<RequestHistoryEntryDto>>(alice, $"/api/requests/{draft.Id}/history")).Select(e => (e.Action, e.Details)).ToList();
        Assert.Equal([RequestAction.Created, RequestAction.Submitted, RequestAction.Approved], story.Select(e => e.Action));
        Assert.Equal("Stock reserved for 2 line(s).", story[^1].Details);
        // The incident stays with support: it records what happened, and closing it is their call.
        Assert.Equal(IncidentStatus.New, (await GetAsync<IncidentDto>(admin, $"/api/incidents/{incidentId}")).Status);
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string path) => (await client.GetFromJsonAsync<T>(path, Json))!;

    private static async Task<T> PostAsync<T>(HttpClient client, string path, object? body, HttpStatusCode expected = HttpStatusCode.Created)
    {
        var response = body is null ? await client.PostAsync(path, null) : await client.PostAsJsonAsync(path, body);
        Assert.True(response.StatusCode == expected, $"{path} → {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task StockCommandAsync(HttpClient client, string path, object? body, HttpStatusCode expected = HttpStatusCode.Created)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Headers = { { "Idempotency-Key", Guid.NewGuid().ToString() } } };
        if (body is not null)
            request.Content = JsonContent.Create(body);
        var response = await client.SendAsync(request);
        Assert.True(response.StatusCode == expected, $"{path} → {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    private static async Task<(decimal OnHand, decimal Reserved)> BalanceAsync(HttpClient client, Guid productId, Guid warehouseId)
    {
        var balance = (await GetAsync<PagedResult<InventoryBalanceDto>>(client, $"/api/inventory/balances?productId={productId}")).Items.Single(b => b.WarehouseId == warehouseId);
        return (balance.QuantityOnHand, balance.QuantityReserved);
    }
}
