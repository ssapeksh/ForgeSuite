using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Pagination;
using ForgeSuite.Contracts.Inventory;
using ForgeSuite.Modules.FlowForge.Api.Contracts;
using ForgeSuite.Modules.FlowForge.Application;
using ForgeSuite.Modules.FlowForge.Domain;
using ForgeSuite.Modules.StockPilot.Api.Contracts;
using ForgeSuite.Modules.StockPilot.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.IntegrationTests.FlowForge;

/// <summary>
/// Phase 5 · P5-2 (ADR-008): the final approval of a stock request holds every line through StockPilot's contract, all or
/// nothing, before the approval is saved; a rejection gives back what an earlier attempt held. Real SQL Server.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class StockRequestApprovalTests(ForgeSuiteApiFactory factory)
{
    private const int Each = 1;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    // Evaluation orders are unique among active rules in the shared test database; this class keeps above 200,000.
    private static int _nextOrder = 200_000;

    private readonly HttpClient _operator = factory.CreateClientAs("approval-operator", Roles.Requester, Roles.InventoryOperator);

    private static string Token() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    private static object Line(Guid productId, Guid warehouseId, decimal quantity) => new { productId, warehouseId, quantity };

    // ---------- The happy path ----------

    [Fact]
    public async Task TheFinalApproval_HoldsEveryLine_AndEachLineKnowsItsHold()
    {
        var (alice, bob, _) = await PeopleAsync();
        var (bolts, cable, pune) = (await ProductAsync(), await ProductAsync(), await WarehouseAsync());
        await ReceiveAsync(bolts.Id, pune.Id, 10);
        await ReceiveAsync(cable.Id, pune.Id, 5);
        var request = await SubmittedAsync(alice, Line(bolts.Id, pune.Id, 4), Line(cable.Id, pune.Id, 5));

        var approved = await OkAsync(bob.PostAsync($"/api/requests/{request.Id}/approve", null));

        Assert.Equal(RequestStatus.Approved, approved.Status);
        Assert.Equal((10m, 4m), await BalanceAsync(bolts.Id, pune.Id));
        Assert.Equal((5m, 5m), await BalanceAsync(cable.Id, pune.Id)); // the whole stock, exactly

        var holds = await HoldsAsync(request.Id);
        Assert.Equal([(1, bolts.Id, 4m), (2, cable.Id, 5m)], holds.Select(h => (h.SourceLine!.Value, h.ProductId, h.Quantity)));
        Assert.All(holds, h => Assert.Equal((ReservationStatus.Active, DecideRequest.StockSourceType, (DateTimeOffset?)null, $"FlowForge request {request.Id}"),
            (h.Status, h.SourceType, h.ExpiresAtUtc, h.Reference)));
        Assert.All(holds, h => Assert.Equal(approved.ApprovalSteps[0].DecidedBy, h.ActorId)); // the approver, not a system account

        var lines = await LinesAsync(alice, request.Id);
        Assert.Equal(holds.Select(h => (Guid?)h.Id), lines.Select(l => l.ReservationId));

        var approvedEntry = (await HistoryAsync(alice, request.Id)).Single(e => e.Action == RequestAction.Approved);
        Assert.Equal("Stock reserved for 2 line(s).", approvedEntry.Details);
    }

    [Fact]
    public async Task OtherRequestTypes_AreApprovedAsBefore_WithNothingHeld()
    {
        var (alice, bob, _) = await PeopleAsync();
        var draft = await CreatedAsync(alice.PostAsJsonAsync("/api/requests", new { title = "Chairs", description = "Two ergonomic chairs" }));
        await OkAsync(alice.PostAsync($"/api/requests/{draft.Id}/submit", null));

        Assert.Equal(RequestStatus.Approved, (await OkAsync(bob.PostAsync($"/api/requests/{draft.Id}/approve", null))).Status);
        Assert.Empty(await HoldsAsync(draft.Id));
    }

    // ---------- Not enough ----------

    [Fact]
    public async Task AShortage_Is409WithEveryShortLine_AndNothingChanges_UntilThereIsEnough()
    {
        var (alice, bob, _) = await PeopleAsync();
        var (bolts, cable, flour, pune) = (await ProductAsync(), await ProductAsync(), await ProductAsync(), await WarehouseAsync());
        await ReceiveAsync(bolts.Id, pune.Id, 10);
        await ReceiveAsync(cable.Id, pune.Id, 5);
        var request = await SubmittedAsync(alice, Line(bolts.Id, pune.Id, 4), Line(cable.Id, pune.Id, 8), Line(flour.Id, pune.Id, 1));

        var refused = await bob.PostAsync($"/api/requests/{request.Id}/approve", null);

        var problem = await ProblemAsync(refused, HttpStatusCode.Conflict, "request.stock_unavailable");
        var shortages = problem.GetProperty("shortages").EnumerateArray().Select(s => (
            s.GetProperty("lineNumber").GetInt32(), s.GetProperty("sku").GetString(), s.GetProperty("warehouseCode").GetString(),
            s.GetProperty("requested").GetDecimal(), s.GetProperty("available").GetDecimal(), s.GetProperty("reason").GetString())).ToList();
        Assert.Equal([(2, cable.Sku, pune.Code, 8m, 5m, "short"), (3, flour.Sku, pune.Code, 1m, 0m, "short")], shortages); // every short line, line 1 isn't
        Assert.Contains($"line 2: {cable.Sku} at {pune.Code}, 5 of 8 available", problem.GetProperty("detail").GetString());

        // Nothing changed: the request and its step are still pending, and nothing is held, not even line 1.
        var stored = await GetAsync(alice, request.Id);
        Assert.Equal((RequestStatus.PendingApproval, ApprovalStepStatus.Pending), (stored.Status, stored.ApprovalSteps[0].Status));
        Assert.Empty(await HoldsAsync(request.Id));
        Assert.Equal((10m, 0m), await BalanceAsync(bolts.Id, pune.Id));
        Assert.All(await LinesAsync(alice, request.Id), l => Assert.Null(l.ReservationId));

        // Stock arrives; the same approval now goes through.
        await ReceiveAsync(cable.Id, pune.Id, 3);
        await ReceiveAsync(flour.Id, pune.Id, 1);
        Assert.Equal(RequestStatus.Approved, (await OkAsync(bob.PostAsync($"/api/requests/{request.Id}/approve", null))).Status);
        Assert.Equal(3, (await HoldsAsync(request.Id)).Count);
    }

    [Fact]
    public async Task AWarehouseClosedSinceSubmit_IsUnavailable_NotShort()
    {
        var (alice, bob, _) = await PeopleAsync();
        var (bolts, pune, closing) = (await ProductAsync(), await WarehouseAsync(), await WarehouseAsync());
        await ReceiveAsync(bolts.Id, pune.Id, 10);
        var request = await SubmittedAsync(alice, Line(bolts.Id, pune.Id, 1), Line(bolts.Id, closing.Id, 1));
        Assert.Equal(HttpStatusCode.OK, (await _operator.PostAsync($"/api/warehouses/{closing.Id}/deactivate", null)).StatusCode);

        var problem = await ProblemAsync(await bob.PostAsync($"/api/requests/{request.Id}/approve", null), HttpStatusCode.Conflict, "request.stock_unavailable");

        var shortage = Assert.Single(problem.GetProperty("shortages").EnumerateArray());
        Assert.Equal((2, "unavailable"), (shortage.GetProperty("lineNumber").GetInt32(), shortage.GetProperty("reason").GetString()));
        Assert.Empty(await HoldsAsync(request.Id));
    }

    [Fact]
    public async Task InATwoStepFlow_OnlyTheLastApprovalHoldsStock()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        var bob = org.ClientFor(await org.PersonAsync("bob", org.TeamLead));
        var carol = org.ClientFor(await org.PersonAsync("carol", org.Manager));
        var key = $"stock-two-step-{org.Suffix}";
        await Is201Async(org.Admin.PostAsJsonAsync("/api/approval-flows", new
        {
            key, name = "Stock, two steps",
            steps = new[] { new { name = "Team lead", kind = "ReportingLine", levelsUp = 1 }, new { name = "Manager", kind = "ReportingLine", levelsUp = 2 } },
        }));
        await Is201Async(org.Admin.PostAsJsonAsync("/api/approval-flow-rules", new
        {
            name = $"Stock in {org.Suffix}", evaluationOrder = Interlocked.Increment(ref _nextOrder), flowKey = key, departmentId = org.DepartmentId,
            requestTypeCode = "STOCK",
        }));
        var (bolts, pune) = (await ProductAsync(), await WarehouseAsync());
        await ReceiveAsync(bolts.Id, pune.Id, 10);
        var request = await SubmittedAsync(alice, Line(bolts.Id, pune.Id, 6));

        var afterBob = await OkAsync(bob.PostAsync($"/api/requests/{request.Id}/approve", null));
        Assert.Equal(RequestStatus.PendingApproval, afterBob.Status);
        Assert.Empty(await HoldsAsync(request.Id)); // not yet: the request may still be rejected at step 2

        Assert.Equal(RequestStatus.Approved, (await OkAsync(carol.PostAsync($"/api/requests/{request.Id}/approve", null))).Status);
        Assert.Equal((10m, 6m), await BalanceAsync(bolts.Id, pune.Id));
    }

    // ---------- Holds left by a crash ----------

    [Fact]
    public async Task AnEarlyHold_LeftByACrash_IsReusedByTheApproval_NotHeldTwice()
    {
        var (alice, bob, _) = await PeopleAsync();
        var (bolts, pune) = (await ProductAsync(), await WarehouseAsync());
        await ReceiveAsync(bolts.Id, pune.Id, 10);
        var request = await SubmittedAsync(alice, Line(bolts.Id, pune.Id, 4));
        // An approval that reserved, then died before FlowForge saved: the request is pending, the stock is held.
        var early = await ReserveDirectlyAsync(request.Id, new StockLineRequest(1, bolts.Id, pune.Id, 4));

        await OkAsync(bob.PostAsync($"/api/requests/{request.Id}/approve", null));

        Assert.Equal(early, Assert.Single(await HoldsAsync(request.Id)).Id);
        Assert.Equal((10m, 4m), await BalanceAsync(bolts.Id, pune.Id)); // 4, not 8
    }

    [Fact]
    public async Task Reject_ReleasesAnEarlyHold_AndSaysSo_ARejectWithNothingHeldSaysNothing()
    {
        var (alice, bob, _) = await PeopleAsync();
        var (bolts, pune) = (await ProductAsync(), await WarehouseAsync());
        await ReceiveAsync(bolts.Id, pune.Id, 10);
        var crashed = await SubmittedAsync(alice, Line(bolts.Id, pune.Id, 4));
        var clean = await SubmittedAsync(alice, Line(bolts.Id, pune.Id, 1));
        var early = await ReserveDirectlyAsync(crashed.Id, new StockLineRequest(1, bolts.Id, pune.Id, 4));

        await OkAsync(bob.PostAsJsonAsync($"/api/requests/{crashed.Id}/reject", new { comment = "Not this quarter" }));
        await OkAsync(bob.PostAsJsonAsync($"/api/requests/{clean.Id}/reject", new { comment = "Not this quarter" }));

        var released = (await _operator.GetFromJsonAsync<StockReservationDto>($"/api/inventory/reservations/{early}", Json))!;
        Assert.Equal(ReservationStatus.Released, released.Status);
        Assert.Equal((10m, 0m), await BalanceAsync(bolts.Id, pune.Id));
        Assert.Equal("Released 1 stock hold(s) left by an earlier approval attempt.",
            (await HistoryAsync(alice, crashed.Id)).Single(e => e.Action == RequestAction.Rejected).Details);
        Assert.Null((await HistoryAsync(alice, clean.Id)).Single(e => e.Action == RequestAction.Rejected).Details);
    }

    // ---------- At the same moment ----------

    [Fact]
    public async Task TwoHoldersApprovingAtOnce_OneWins_AndEachLineIsHeldOnce()
    {
        var (alice, bob, carol) = await PeopleAsync();
        var (bolts, cable, pune) = (await ProductAsync(), await ProductAsync(), await WarehouseAsync());
        await ReceiveAsync(bolts.Id, pune.Id, 100);
        await ReceiveAsync(cable.Id, pune.Id, 100);

        for (var round = 0; round < 8; round++)
        {
            var request = await SubmittedAsync(alice, Line(bolts.Id, pune.Id, 2), Line(cable.Id, pune.Id, 3));
            var answers = await Task.WhenAll(bob.PostAsync($"/api/requests/{request.Id}/approve", null), carol.PostAsync($"/api/requests/{request.Id}/approve", null));

            Assert.Equal(1, answers.Count(a => a.StatusCode == HttpStatusCode.OK));
            await ProblemAsync(answers.Single(a => a.StatusCode != HttpStatusCode.OK), HttpStatusCode.Conflict, "request.not_pending");
            Assert.Equal([1, 2], (await HoldsAsync(request.Id)).Select(h => h.SourceLine!.Value).Order());
        }

        Assert.Equal((100m, 16m), await BalanceAsync(bolts.Id, pune.Id));
        Assert.Equal((100m, 24m), await BalanceAsync(cable.Id, pune.Id));
    }

    [Fact]
    public async Task ApproveAndRejectAtOnce_NeverLeaveAnApprovedRequestWithoutItsStock()
    {
        var (alice, bob, carol) = await PeopleAsync();
        var (bolts, pune) = (await ProductAsync(), await WarehouseAsync());
        await ReceiveAsync(bolts.Id, pune.Id, 1000);
        var approved = 0;

        for (var round = 0; round < 12; round++)
        {
            var request = await SubmittedAsync(alice, Line(bolts.Id, pune.Id, 1));
            var answers = await Task.WhenAll(
                bob.PostAsync($"/api/requests/{request.Id}/approve", null),
                carol.PostAsJsonAsync($"/api/requests/{request.Id}/reject", new { comment = "No" }));
            Assert.Equal(1, answers.Count(a => a.StatusCode == HttpStatusCode.OK));

            // Whichever won, FlowForge and StockPilot agree.
            var stored = await GetAsync(alice, request.Id);
            var active = (await HoldsAsync(request.Id)).Count(h => h.Status == ReservationStatus.Active);
            Assert.Equal(stored.Status == RequestStatus.Approved ? 1 : 0, active);
            approved += stored.Status == RequestStatus.Approved ? 1 : 0;
        }

        Assert.Equal((1000m, approved), await BalanceAsync(bolts.Id, pune.Id));
    }

    [Fact]
    public async Task ManyRequestsAgainstLimitedStock_NeverOversell_AndEveryApprovedOneHoldsItsStock()
    {
        var org = await TestOrganization.CreateAsync(factory);
        var alice = org.ClientFor(await org.PersonAsync("alice", org.Engineer));
        var bob = org.ClientFor(await org.PersonAsync("bob", org.TeamLead));
        var (bolts, pune) = (await ProductAsync(), await WarehouseAsync());
        await ReceiveAsync(bolts.Id, pune.Id, 10);
        var requests = new List<RequestResponseDto>();
        for (var i = 0; i < 8; i++)
            requests.Add(await SubmittedAsync(alice, Line(bolts.Id, pune.Id, 3)));

        var answers = await Task.WhenAll(requests.Select(r => bob.PostAsync($"/api/requests/{r.Id}/approve", null)));

        Assert.Equal(3, answers.Count(a => a.StatusCode == HttpStatusCode.OK)); // 3 × 3 = 9 of 10; a fourth would oversell
        Assert.All(answers.Where(a => a.StatusCode != HttpStatusCode.OK), a => Assert.Equal(HttpStatusCode.Conflict, a.StatusCode));
        Assert.Equal((10m, 9m), await BalanceAsync(bolts.Id, pune.Id));
        foreach (var request in requests)
        {
            var stored = await GetAsync(alice, request.Id);
            Assert.Equal(stored.Status == RequestStatus.Approved ? 1 : 0, (await HoldsAsync(request.Id)).Count);
        }
    }

    [Fact]
    public async Task TwoRequestsWithTheirLinesInOppositeOrders_DontDeadlock()
    {
        var (alice, bob, carol) = await PeopleAsync();
        var products = new[] { await ProductAsync(), await ProductAsync(), await ProductAsync() };
        var pune = await WarehouseAsync();
        foreach (var product in products)
            await ReceiveAsync(product.Id, pune.Id, 1000);

        for (var round = 0; round < 10; round++)
        {
            var forward = await SubmittedAsync(alice, [.. products.Select(p => Line(p.Id, pune.Id, 1))]);
            var backward = await SubmittedAsync(alice, [.. products.Reverse().Select(p => Line(p.Id, pune.Id, 1))]);

            var answers = await Task.WhenAll(bob.PostAsync($"/api/requests/{forward.Id}/approve", null), carol.PostAsync($"/api/requests/{backward.Id}/approve", null));

            Assert.All(answers, a => Assert.True(a.StatusCode == HttpStatusCode.OK, $"round {round}: {(int)a.StatusCode}"));
        }

        foreach (var product in products)
            Assert.Equal((1000m, 20m), await BalanceAsync(product.Id, pune.Id));
    }

    [Fact]
    public async Task TheContractCalledTwiceAtOnce_ForOneSource_HoldsEachLineOnce()
    {
        var (bolts, cable, pune) = (await ProductAsync(), await ProductAsync(), await WarehouseAsync());
        await ReceiveAsync(bolts.Id, pune.Id, 100);
        await ReceiveAsync(cable.Id, pune.Id, 100);

        for (var round = 0; round < 8; round++)
        {
            // No FlowForge lock here: only the unique index on active source lines keeps these apart.
            var source = Guid.NewGuid();
            var lines = new[] { new StockLineRequest(1, bolts.Id, pune.Id, 2), new StockLineRequest(2, cable.Id, pune.Id, 2) };
            var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ReserveAsync(source, lines)));

            Assert.All(results, r => Assert.True(r.Succeeded));
            Assert.Single(results.Select(r => string.Join(",", r.Reserved.Select(l => l.ReservationId))).Distinct()); // everyone got the same holds
            Assert.Equal(2, (await HoldsAsync(source)).Count);
        }

        Assert.Equal((100m, 16m), await BalanceAsync(bolts.Id, pune.Id));
    }

    // ---------- helpers ----------

    private async Task<(HttpClient Alice, HttpClient Bob, HttpClient Carol)> PeopleAsync()
    {
        var org = await TestOrganization.CreateAsync(factory);
        return (org.ClientFor(await org.PersonAsync("alice", org.Engineer)),
            org.ClientFor(await org.PersonAsync("bob", org.TeamLead)),
            org.ClientFor(await org.PersonAsync("carol", org.TeamLead)));
    }

    private static async Task<RequestResponseDto> SubmittedAsync(HttpClient requester, params object[] lines)
    {
        var draft = await CreatedAsync(requester.PostAsJsonAsync("/api/requests",
            new { title = "Parts for line 3", description = "Parts for the repair.", requestTypeCode = "STOCK", lines }));
        return await OkAsync(requester.PostAsync($"/api/requests/{draft.Id}/submit", null));
    }

    private async Task<Guid> ReserveDirectlyAsync(Guid requestId, params StockLineRequest[] lines)
    {
        var result = await ReserveAsync(requestId, lines);
        Assert.True(result.Succeeded);
        return result.Reserved[0].ReservationId;
    }

    private async Task<ReserveStockResult> ReserveAsync(Guid sourceId, IReadOnlyList<StockLineRequest> lines)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IStockReservations>().ReserveForSourceAsync(
            new StockSource(DecideRequest.StockSourceType, sourceId, $"FlowForge request {sourceId}"), lines, Guid.NewGuid());
    }

    private async Task<IReadOnlyList<StockReservationDto>> HoldsAsync(Guid sourceId) =>
        (await _operator.GetFromJsonAsync<PagedResult<StockReservationDto>>($"/api/inventory/reservations?sourceId={sourceId}&status=Active&pageSize=100", Json))!
        .Items.OrderBy(r => r.SourceLine).ToList();

    private async Task<ProductDto> ProductAsync()
    {
        var sku = $"AP-{Token()}";
        var response = await _operator.PostAsJsonAsync("/api/products",
            new { sku, name = $"Item {sku}", categoryId = 1, unitOfMeasureId = Each, reorderThreshold = 0 });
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

    private async Task<(decimal OnHand, decimal Reserved)> BalanceAsync(Guid productId, Guid warehouseId)
    {
        var balances = await _operator.GetFromJsonAsync<PagedResult<InventoryBalanceDto>>($"/api/inventory/balances?productId={productId}&pageSize=100", Json);
        var balance = balances!.Items.Single(b => b.WarehouseId == warehouseId);
        return (balance.QuantityOnHand, balance.QuantityReserved);
    }

    private static async Task<RequestResponseDto> GetAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<RequestResponseDto>($"/api/requests/{id}", Json))!;

    private static async Task<IReadOnlyList<RequestLineDto>> LinesAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<List<RequestLineDto>>($"/api/requests/{id}/lines", Json))!;

    private static async Task<IReadOnlyList<RequestHistoryEntryDto>> HistoryAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<List<RequestHistoryEntryDto>>($"/api/requests/{id}/history", Json))!;

    private static async Task<RequestResponseDto> CreatedAsync(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<RequestResponseDto>(Json))!;
    }

    private static async Task Is201Async(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }

    private static async Task<RequestResponseDto> OkAsync(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<RequestResponseDto>(Json))!;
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
