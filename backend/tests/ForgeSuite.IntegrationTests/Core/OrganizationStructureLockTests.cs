using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.Core.Api.Contracts;
using ForgeSuite.Modules.Core.Application;
using ForgeSuite.Modules.Core.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.IntegrationTests.Core;

/// <summary>
/// ISSUE-024: two re-parentings at the same moment each check the OLD chain, both pass, and together make a loop
/// (write skew). Re-parenting is serialised by an application lock (ADR-009). A real race is too fast to hit on
/// demand, so the "slow" host pauses right after reading the chain: without the lock both requests read the old
/// chain inside that pause; with it, the second waits and reads the new one.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class OrganizationStructureLockTests(ForgeSuiteApiFactory factory)
{
    private const string Admin = "org-lock-admin";
    private static readonly TimeSpan PauseAfterChainRead = TimeSpan.FromMilliseconds(400);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _admin = factory.CreateClientAs(Admin, Roles.Admin);

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20].ToUpperInvariant();

    [Fact]
    public async Task OppositeReportingLines_AtTheSameMoment_OneWinsAndNoLoop()
    {
        var department = await CreateDepartmentAsync(Unique("LCK"), null);
        var top = await CreatePositionAsync(department.Id, "Top", 3, null);
        var x = await CreatePositionAsync(department.Id, "Pos X", 2, top.Id);
        var y = await CreatePositionAsync(department.Id, "Pos Y", 2, top.Id);
        var (first, second) = SlowClients();

        var responses = await Task.WhenAll(
            PutAsync(first, $"/api/org/positions/{x.Id}", new { departmentId = department.Id, title = "Pos X", rank = 2, reportsToPositionId = y.Id }, x.ETag),
            PutAsync(second, $"/api/org/positions/{y.Id}", new { departmentId = department.Id, title = "Pos Y", rank = 2, reportsToPositionId = x.Id }, y.ETag));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
        await AssertCodeAsync(responses.Single(r => r.StatusCode == HttpStatusCode.Conflict), "position.cycle");
        var (xNow, yNow) = (await GetPositionAsync(x.Id), await GetPositionAsync(y.Id));
        Assert.False(xNow.ReportsToPositionId == y.Id && yNow.ReportsToPositionId == x.Id, "X and Y report to each other");
    }

    [Fact]
    public async Task OppositeDepartmentMoves_AtTheSameMoment_OneWinsAndNoLoop()
    {
        var root = await CreateDepartmentAsync(Unique("ROOT"), null);
        var a = await CreateDepartmentAsync(Unique("A"), root.Id);
        var b = await CreateDepartmentAsync(Unique("B"), root.Id);
        var (first, second) = SlowClients();

        var responses = await Task.WhenAll(
            PutAsync(first, $"/api/org/departments/{a.Id}", new { name = a.Name, parentDepartmentId = b.Id }, a.ETag),
            PutAsync(second, $"/api/org/departments/{b.Id}", new { name = b.Name, parentDepartmentId = a.Id }, b.ETag));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
        await AssertCodeAsync(responses.Single(r => r.StatusCode == HttpStatusCode.Conflict), "department.cycle");
        var (aNow, bNow) = (await GetDepartmentAsync(a.Id), await GetDepartmentAsync(b.Id));
        Assert.False(aNow.ParentDepartmentId == b.Id && bNow.ParentDepartmentId == a.Id, "A and B are each other's parent");
    }

    [Fact]
    public async Task Reparenting_WhileTheStructureIsLocked_GivesUpWith409AndChangesNothing()
    {
        var department = await CreateDepartmentAsync(Unique("BUSY"), null);
        var top = await CreatePositionAsync(department.Id, "Top", 3, null);
        var other = await CreatePositionAsync(department.Id, "Other", 3, null);
        var worker = await CreatePositionAsync(department.Id, "Worker", 1, top.Id);
        var impatient = ClientFor(factory.WithWebHostBuilder(b => b.UseSetting("Organization:StructureLockTimeout", "00:00:00.200")));

        await using (await HoldLockAsync("core.reporting-lines"))
        {
            var response = await PutAsync(impatient, $"/api/org/positions/{worker.Id}",
                new { departmentId = department.Id, title = "Worker", rank = 1, reportsToPositionId = other.Id }, worker.ETag);

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            await AssertCodeAsync(response, "org.change_in_progress");
        }

        Assert.Equal(top.Id, (await GetPositionAsync(worker.Id)).ReportsToPositionId);
    }

    [Fact]
    public async Task Rename_DoesNotWaitForTheLock()
    {
        var department = await CreateDepartmentAsync(Unique("REN"), null);
        var position = await CreatePositionAsync(department.Id, "Before", 1, null);
        var impatient = ClientFor(factory.WithWebHostBuilder(b => b.UseSetting("Organization:StructureLockTimeout", "00:00:00.200")));

        await using (await HoldLockAsync("core.reporting-lines"))
        {
            var response = await PutAsync(impatient, $"/api/org/positions/{position.Id}",
                new { departmentId = department.Id, title = "After", rank = 1, reportsToPositionId = (int?)null }, position.ETag);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    // ---------- helpers ----------

    /// <summary>Two clients of a host whose store pauses after every chain read (see the class summary).</summary>
    private (HttpClient First, HttpClient Second) SlowClients()
    {
        var slow = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            var original = services.Single(d => d.ServiceType == typeof(IOrganizationStore));
            var implementation = original.ImplementationType!;
            services.Remove(original);
            services.AddScoped(sp => PauseAfterChainReads.Wrap(
                (IOrganizationStore)ActivatorUtilities.CreateInstance(sp, implementation), PauseAfterChainRead));
        }));
        return (ClientFor(slow), ClientFor(slow));
    }

    private HttpClient ClientFor(WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Tokens.Create(Admin, Roles.Admin));
        return client;
    }

    /// <summary>Takes the application lock on a separate connection, as another admin's save in progress would.</summary>
    private async Task<IAsyncDisposable> HoldLockAsync(string resource)
    {
        using var scope = factory.Services.CreateScope();
        var connection = new SqlConnection(scope.ServiceProvider.GetRequiredService<CoreDbContext>().Database.GetConnectionString());
        await connection.OpenAsync();
        var transaction = connection.BeginTransaction();
        await using var command = new SqlCommand("EXEC sp_getapplock @Resource, 'Exclusive', 'Transaction', 0", connection, transaction);
        command.Parameters.AddWithValue("@Resource", resource);
        await command.ExecuteNonQueryAsync();
        return new HeldLock(connection, transaction);
    }

    private sealed class HeldLock(SqlConnection connection, SqlTransaction transaction) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await transaction.RollbackAsync();
            await connection.DisposeAsync();
        }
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

    private async Task<PositionDto> GetPositionAsync(int id) =>
        (await _admin.GetFromJsonAsync<PositionDto>($"/api/org/positions/{id}", Json))!;

    private async Task<DepartmentDto> GetDepartmentAsync(int id) =>
        (await _admin.GetFromJsonAsync<DepartmentDto>($"/api/org/departments/{id}", Json))!;

    private static async Task AssertCodeAsync(HttpResponseMessage response, string code)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }
}

/// <summary>Wraps the real store and pauses after each chain read; every other call passes straight through.</summary>
public class PauseAfterChainReads : DispatchProxy
{
    private IOrganizationStore _inner = null!;
    private TimeSpan _pause;

    public static IOrganizationStore Wrap(IOrganizationStore inner, TimeSpan pause)
    {
        var proxy = Create<IOrganizationStore, PauseAfterChainReads>();
        var self = (PauseAfterChainReads)(object)proxy;
        self._inner = inner;
        self._pause = pause;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var result = targetMethod!.Invoke(_inner, args);
        return targetMethod.Name is nameof(IOrganizationStore.GetReportingChainIdsAsync) or nameof(IOrganizationStore.GetDepartmentAncestorIdsAsync)
            ? PauseAsync((Task<IReadOnlyList<int>>)result!)
            : result;
    }

    private async Task<IReadOnlyList<int>> PauseAsync(Task<IReadOnlyList<int>> read)
    {
        var chain = await read;
        await Task.Delay(_pause);
        return chain;
    }
}
