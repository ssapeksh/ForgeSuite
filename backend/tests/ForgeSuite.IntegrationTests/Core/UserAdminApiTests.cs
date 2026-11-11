using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.Core.Api.Contracts;
using ForgeSuite.Modules.Core.Application;
using ForgeSuite.Modules.Core.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.IntegrationTests.Core;

/// <summary>
/// P6-4a: what Admin › Users needs from the API. Assignments come with names and with who assigned and last changed
/// them (audit columns); two admins promoting different assignments of one user at once can't leave two primaries.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class UserAdminApiTests(ForgeSuiteApiFactory factory)
{
    private const string FirstAdmin = "users-admin-one";
    private const string SecondAdmin = "users-admin-two";
    private static readonly TimeSpan PauseAfterAssignmentsRead = TimeSpan.FromMilliseconds(400);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _first = factory.CreateClientAs(FirstAdmin, Roles.Admin);
    private readonly HttpClient _second = factory.CreateClientAs(SecondAdmin, Roles.Admin);

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20].ToUpperInvariant();

    [Fact]
    public async Task Assignments_ComeWithNames_AndWhoAssignedAndLastChangedThem()
    {
        var user = await PreProvisionAsync(Unique("named").ToLowerInvariant(), "Nina Named");
        var department = await CreateDepartmentAsync(Unique("NAM"), "Treasury");
        var analyst = await CreatePositionAsync(department.Id, "Analyst");
        var lead = await CreatePositionAsync(department.Id, "Team Lead");

        // The first admin assigns both; the command's answer already carries the names.
        var first = await AssignAsync(_first, user.Id, analyst.Id);
        Assert.Equal(("Nina Named", "Analyst", department.Id, "Treasury", FirstAdmin, FirstAdmin, true),
            (first.UserDisplayName, first.PositionTitle, first.DepartmentId, first.DepartmentName, first.CreatedByName, first.UpdatedByName,
                first.IsPrimary));
        var second = await AssignAsync(_first, user.Id, lead.Id);

        // The second admin promotes the lead role: both rows change (one demoted, one promoted), so both name them.
        var promoted = await _second.PostAsync($"/api/org/assignments/{second.Id}/make-primary", null);
        Assert.Equal(HttpStatusCode.OK, promoted.StatusCode);
        Assert.Equal(SecondAdmin, (await promoted.Content.ReadFromJsonAsync<AssignmentDto>(Json))!.UpdatedByName);

        var mine = await ListAsync($"userId={user.Id}");
        Assert.Equal([(analyst.Id, false, FirstAdmin, SecondAdmin), (lead.Id, true, FirstAdmin, SecondAdmin)],
            mine.Select(a => (a.PositionId, a.IsPrimary, a.CreatedByName, a.UpdatedByName)));

        // Ending is a change too; the ended row only shows with includeEnded.
        var ended = await _first.PostAsJsonAsync($"/api/org/assignments/{first.Id}/end", new { });
        Assert.Equal(HttpStatusCode.OK, ended.StatusCode);
        Assert.Single(await ListAsync($"userId={user.Id}"));
        var history = await ListAsync($"userId={user.Id}&includeEnded=true");
        var endedRow = Assert.Single(history, a => a.Id == first.Id);
        Assert.Equal((FirstAdmin, true), (endedRow.UpdatedByName, endedRow.EndsOnUtc is not null));

        // Holders of a position, by name.
        Assert.Equal(["Nina Named"], (await ListAsync($"positionId={lead.Id}")).Select(a => a.UserDisplayName));
    }

    [Fact]
    public async Task AssignmentsMadeWithNobodySignedIn_AreBySystem_WithNoName()
    {
        // What the demo seeder does, without running it: DemoOrganizationSeederTests needs to be the first to seed (ISSUE-092).
        var user = await PreProvisionAsync(Unique("sys").ToLowerInvariant(), "Sam System");
        var position = await CreatePositionAsync((await CreateDepartmentAsync(Unique("SYS"), "Seeded unit")).Id, "Seeded role");
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AssignPosition>()
                .HandleAsync(new AssignPositionCommand(user.Id, position.Id, MakePrimary: false), CancellationToken.None);

        var seeded = Assert.Single(await ListAsync($"userId={user.Id}"));

        Assert.Equal((Guid.Empty, (string?)null, Guid.Empty, (string?)null), (seeded.CreatedBy, seeded.CreatedByName, seeded.UpdatedBy, seeded.UpdatedByName));
    }

    [Fact]
    public async Task TwoAdminsPromotingDifferentAssignmentsAtOnce_OneWins_TheOtherGets409_AndThereIsOnePrimary() // decision 5a
    {
        var user = await PreProvisionAsync(Unique("race").ToLowerInvariant(), "Rae Race");
        var department = await CreateDepartmentAsync(Unique("RAC"), "Race unit");
        await AssignAsync(_first, user.Id, (await CreatePositionAsync(department.Id, "Primary now")).Id);
        var x = await AssignAsync(_first, user.Id, (await CreatePositionAsync(department.Id, "Candidate X")).Id);
        var y = await AssignAsync(_first, user.Id, (await CreatePositionAsync(department.Id, "Candidate Y")).Id);
        var (one, two) = SlowClients();

        // Both read "the current primary is the first one" inside the pause; each demotes it and promotes its own.
        var responses = await Task.WhenAll(
            one.PostAsync($"/api/org/assignments/{x.Id}/make-primary", null),
            two.PostAsync($"/api/org/assignments/{y.Id}/make-primary", null));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
        using var problem = JsonDocument.Parse(await responses.Single(r => r.StatusCode == HttpStatusCode.Conflict).Content.ReadAsStringAsync());
        Assert.Equal("conflict.duplicate", problem.RootElement.GetProperty("code").GetString());
        var primaries = (await ListAsync($"userId={user.Id}")).Where(a => a.IsPrimary).ToList();
        var winner = Assert.Single(primaries);
        Assert.Contains(winner.Id, new[] { x.Id, y.Id });
    }

    [Fact]
    public async Task OnlyAdmins_SeeAssignments()
    {
        var response = await factory.CreateClientAs("users-not-admin", Roles.Requester).GetAsync("/api/org/assignments");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // ---------- helpers ----------

    private (HttpClient One, HttpClient Two) SlowClients()
    {
        var slow = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            var original = services.Single(d => d.ServiceType == typeof(IOrganizationStore));
            var implementation = original.ImplementationType!;
            services.Remove(original);
            services.AddScoped(sp => PauseAfterAssignmentsReads.Wrap(
                (IOrganizationStore)ActivatorUtilities.CreateInstance(sp, implementation), PauseAfterAssignmentsRead));
        }));
        return (ClientFor(slow, FirstAdmin), ClientFor(slow, SecondAdmin));
    }

    private HttpClient ClientFor(WebApplicationFactory<Program> host, string subject)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Tokens.Create(subject, Roles.Admin));
        return client;
    }

    private async Task<List<AssignmentDto>> ListAsync(string query) =>
        (await _first.GetFromJsonAsync<List<AssignmentDto>>($"/api/org/assignments?{query}", Json))!;

    private async Task<UserDto> PreProvisionAsync(string subject, string displayName)
    {
        var response = await _first.PostAsJsonAsync("/api/users", new { externalSubjectId = subject, displayName });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<UserDto>(Json))!;
    }

    private async Task<DepartmentDto> CreateDepartmentAsync(string code, string name)
    {
        var response = await _first.PostAsJsonAsync("/api/org/departments", new { code, name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DepartmentDto>(Json))!;
    }

    private async Task<PositionDto> CreatePositionAsync(int departmentId, string title)
    {
        var response = await _first.PostAsJsonAsync("/api/org/positions", new { departmentId, title, rank = 10 });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PositionDto>(Json))!;
    }

    private static async Task<AssignmentDto> AssignAsync(HttpClient admin, Guid userId, int positionId)
    {
        var response = await admin.PostAsJsonAsync("/api/org/assignments", new { userId, positionId, makePrimary = false });
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<AssignmentDto>(Json))!;
    }
}

/// <summary>Wraps the real store and pauses after reading a user's assignments; every other call passes straight through.</summary>
public class PauseAfterAssignmentsReads : DispatchProxy
{
    private IOrganizationStore _inner = null!;
    private TimeSpan _pause;

    public static IOrganizationStore Wrap(IOrganizationStore inner, TimeSpan pause)
    {
        var proxy = Create<IOrganizationStore, PauseAfterAssignmentsReads>();
        var self = (PauseAfterAssignmentsReads)(object)proxy;
        self._inner = inner;
        self._pause = pause;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var result = targetMethod!.Invoke(_inner, args);
        return targetMethod.Name == nameof(IOrganizationStore.GetUserAssignmentsAsync) ? PauseAsync((Task<UserAssignments>)result!) : result;
    }

    private async Task<UserAssignments> PauseAsync(Task<UserAssignments> read)
    {
        var assignments = await read;
        await Task.Delay(_pause);
        return assignments;
    }
}
