using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Idempotency;
using ForgeSuite.Modules.StockPilot.Api.Contracts;
using ForgeSuite.Modules.StockPilot.Application;
using ForgeSuite.Modules.StockPilot.Domain;
using ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.IntegrationTests.StockPilot;

/// <summary>
/// Gate 2: "no oversell proven, every change audited". After a mixed parallel workload, every balance in the database
/// (this test's and whatever the tests before it left) must be exactly what its ledger says, every reservation and
/// transfer must have exactly its movements, and nothing may have gone negative.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class LedgerInvariantTests(ForgeSuiteApiFactory factory)
{
    private const int Each = 1;
    private const int Found = 3, Damaged = 1;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _operator = factory.CreateClientAs("invariant-operator", Roles.Requester, Roles.InventoryOperator);

    [Fact]
    public async Task AfterAMixedParallelWorkload_EveryBalance_ReconcilesWithItsLedger()
    {
        var (product, a, b) = await SetUpAsync(onHandEach: 40);
        var random = new Random(2026); // fixed seed: the same mix every run

        // Wave 1, all at once: receipts, issues, adjustments both ways, transfers both ways, reservations. Some are
        // refused for lack of stock; a refusal must leave no trace.
        var wave1 = Enumerable.Range(0, 120).Select(i => StockCommand(i, product, random.Next(2) == 0 ? (a, b) : (b, a), random.Next(1, 4))).ToList();
        var responses = await Task.WhenAll(wave1);
        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.Conflict }));

        var reservations = new List<Guid>();
        foreach (var made in responses.Where((r, i) => IsReservation(i) && r.StatusCode == HttpStatusCode.Created))
            reservations.Add((await made.Content.ReadFromJsonAsync<StockReservationDto>(Json))!.Id);
        Assert.True(reservations.Count >= 10, $"only {reservations.Count} reservations were made");

        // Wave 2, all at once: end every reservation, a third each by release, consume and expiry (the job), while
        // more issues and transfers compete for the same balances.
        await MakeOverdueAsync(reservations.Where((_, i) => i % 3 == 2).ToArray());
        var ends = reservations.Where((_, i) => i % 3 != 2).Select((id, i) => Command($"reservations/{id}/{(i % 2 == 0 ? "release" : "consume")}", body: null));
        var competing = Enumerable.Range(0, 20).Select(i => StockCommand(i % 2 == 0 ? 1 : 3, product, i % 4 < 2 ? (a, b) : (b, a), 1));
        var people = Task.WhenAll(ends.Concat(competing).ToList());
        await Task.WhenAll(people, RunExpiryAsync());
        Assert.All(await people, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Created, HttpStatusCode.Conflict }));

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StockPilotDbContext>();

        Assert.Empty(await BalancesThatDisagreeWithTheirLedgerAsync(db));
        Assert.Empty(await TransfersWithoutExactlyTheirTwoHalvesAsync(db));
        Assert.Empty(await ReservationsWithoutExactlyTheirMovementsAsync(db));
        Assert.Equal(0, await db.StockReservations.CountAsync(r => reservations.Contains(r.Id) && r.Status == ReservationStatus.Active));
    }

    /// <summary>
    /// For each balance: the signed sum of its movements is its on-hand and reserved quantity, its active reservations
    /// add up to what it has reserved, and its newest movement's snapshot is the balance itself.
    /// </summary>
    private static Task<List<string>> BalancesThatDisagreeWithTheirLedgerAsync(StockPilotDbContext db)
    {
        // Built from constants and the domain's enums only, never from input, so no parameters are needed.
        var sql = $"""
            SELECT CONCAT(b.ProductId, N' @ ', b.WarehouseId, N': on hand ', b.QuantityOnHand, N' (ledger ', l.OnHand, N', last ', last.OnHandAfter,
                          N'), reserved ', b.QuantityReserved, N' (ledger ', l.Reserved, N', last ', last.ReservedAfter, N', active ', r.Held, N')') AS Value
            FROM [stockpilot].[InventoryBalances] b
            OUTER APPLY (SELECT SUM({Signed(MovementTypes.OnHandDirection)}) AS OnHand, SUM({Signed(MovementTypes.ReservedDirection)}) AS Reserved
                         FROM [stockpilot].[StockMovements] m WHERE m.ProductId = b.ProductId AND m.WarehouseId = b.WarehouseId) l
            OUTER APPLY (SELECT TOP (1) m.OnHandAfter, m.ReservedAfter
                         FROM [stockpilot].[StockMovements] m WHERE m.ProductId = b.ProductId AND m.WarehouseId = b.WarehouseId ORDER BY m.Id DESC) last
            OUTER APPLY (SELECT ISNULL(SUM(x.Quantity), 0) AS Held
                         FROM [stockpilot].[StockReservations] x WHERE x.ProductId = b.ProductId AND x.WarehouseId = b.WarehouseId AND x.Status = N'Active') r
            WHERE b.QuantityOnHand <> ISNULL(l.OnHand, 0) OR b.QuantityReserved <> ISNULL(l.Reserved, 0) OR b.QuantityReserved <> r.Held
               OR last.OnHandAfter IS NULL OR last.OnHandAfter <> b.QuantityOnHand OR last.ReservedAfter <> b.QuantityReserved
            """;
        return db.Database.SqlQueryRaw<string>(sql).ToListAsync();
    }

    /// <summary>Exactly one TransferOut at the source and one TransferIn at the destination, each for the transfer's quantity.</summary>
    private static Task<List<string>> TransfersWithoutExactlyTheirTwoHalvesAsync(StockPilotDbContext db) =>
        db.Database.SqlQueryRaw<string>("""
            SELECT CONCAT(N'transfer ', t.Id) AS Value
            FROM [stockpilot].[StockTransfers] t
            WHERE (SELECT COUNT(*) FROM [stockpilot].[StockMovements] m WHERE m.TransferId = t.Id) <> 2
               OR NOT EXISTS (SELECT 1 FROM [stockpilot].[StockMovements] m WHERE m.TransferId = t.Id AND m.Type = N'TransferOut'
                              AND m.ProductId = t.ProductId AND m.WarehouseId = t.FromWarehouseId AND m.Quantity = t.Quantity)
               OR NOT EXISTS (SELECT 1 FROM [stockpilot].[StockMovements] m WHERE m.TransferId = t.Id AND m.Type = N'TransferIn'
                              AND m.ProductId = t.ProductId AND m.WarehouseId = t.ToWarehouseId AND m.Quantity = t.Quantity)
            """).ToListAsync();

    /// <summary>One Reserve for the reservation's quantity; and once it has ended, exactly one movement that says how.</summary>
    private static Task<List<string>> ReservationsWithoutExactlyTheirMovementsAsync(StockPilotDbContext db)
    {
        var closingMovement = string.Join(" ", Enum.GetValues<ReservationStatus>().Where(s => s != ReservationStatus.Active)
            .Select(s => $"WHEN N'{s}' THEN N'{s.ClosingMovement()}'"));
        var sql = $"""
            SELECT CONCAT(N'reservation ', x.Id, N' (', x.Status, N')') AS Value
            FROM [stockpilot].[StockReservations] x
            WHERE NOT EXISTS (SELECT 1 FROM [stockpilot].[StockMovements] m WHERE m.ReservationId = x.Id AND m.Type = N'Reserve' AND m.Quantity = x.Quantity)
               OR (SELECT COUNT(*) FROM [stockpilot].[StockMovements] m WHERE m.ReservationId = x.Id) <> CASE x.Status WHEN N'Active' THEN 1 ELSE 2 END
               OR (x.Status <> N'Active' AND NOT EXISTS (SELECT 1 FROM [stockpilot].[StockMovements] m WHERE m.ReservationId = x.Id
                   AND m.Type = CASE x.Status {closingMovement} END))
            """;
        return db.Database.SqlQueryRaw<string>(sql).ToListAsync();
    }

    /// <summary>A movement's signed effect, built from the domain's own directions so the SQL can't drift from them.</summary>
    private static string Signed(Func<MovementType, int> direction) =>
        "CASE m.Type " + string.Join(" ", Enum.GetValues<MovementType>().Select(t => $"WHEN N'{t}' THEN {direction(t)} * m.Quantity")) + " END";

    // ---------- helpers ----------

    /// <summary>Command number <paramref name="i"/> of the mix, in turn: receipt, issue, adjustment, transfer, two reservations.</summary>
    private Task<HttpResponseMessage> StockCommand(int i, Guid product, (Guid Here, Guid There) warehouses, int quantity)
    {
        var (here, there) = warehouses;
        var adjustIn = i % 12 == 2;
        return (i % 6) switch
        {
            0 => Command("receipts", new { productId = product, warehouseId = here, quantity }),
            1 => Command("issues", new { productId = product, warehouseId = here, quantity }),
            2 => Command("adjustments", new { productId = product, warehouseId = here, direction = adjustIn ? "In" : "Out", quantity,
                reasonId = adjustIn ? Found : Damaged }),
            3 => Command("transfers", new { productId = product, fromWarehouseId = here, toWarehouseId = there, quantity }),
            _ => Command("reservations", new { productId = product, warehouseId = here, quantity, expiresAtUtc = DateTimeOffset.UtcNow.AddHours(1) }),
        };
    }

    private static bool IsReservation(int i) => i % 6 >= 4;

    private Task<HttpResponseMessage> Command(string path, object? body) => _operator.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/{path}")
    {
        Content = body is null ? null : JsonContent.Create(body),
        Headers = { { IdempotencyKey.HeaderName, Guid.NewGuid().ToString() } },
    });

    private async Task RunExpiryAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ExpireReservations>().RunAsync(batchSize: 100, CancellationToken.None);
    }

    private async Task MakeOverdueAsync(Guid[] ids)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StockPilotDbContext>();
        await db.StockReservations.Where(r => ids.Contains(r.Id))
            .ExecuteUpdateAsync(x => x.SetProperty(r => r.ExpiresAtUtc, DateTimeOffset.UtcNow.AddSeconds(-1)));
    }

    private async Task<(Guid Product, Guid A, Guid B)> SetUpAsync(decimal onHandEach)
    {
        var token = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var product = await _operator.PostAsJsonAsync("/api/products",
            new { sku = $"INV-{token}", name = $"Invariant {token}", categoryId = 1, unitOfMeasureId = Each, reorderThreshold = 0 });
        Assert.Equal(HttpStatusCode.Created, product.StatusCode);
        var productId = (await product.Content.ReadFromJsonAsync<ProductDto>(Json))!.Id;

        var warehouses = new List<Guid>();
        foreach (var side in new[] { "A", "B" })
        {
            var created = await _operator.PostAsJsonAsync("/api/warehouses", new { code = $"I{side}-{token[..8]}", name = $"Invariant {side}" });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var id = (await created.Content.ReadFromJsonAsync<WarehouseDto>(Json))!.Id;
            Assert.Equal(HttpStatusCode.Created, (await Command("receipts", new { productId, warehouseId = id, quantity = onHandEach })).StatusCode);
            warehouses.Add(id);
        }

        return (productId, warehouses[0], warehouses[1]);
    }
}
