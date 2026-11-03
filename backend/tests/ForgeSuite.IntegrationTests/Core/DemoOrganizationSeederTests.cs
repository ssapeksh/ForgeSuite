using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.Modules.Core;
using ForgeSuite.Modules.Core.Api.Contracts;

namespace ForgeSuite.IntegrationTests.Core;

/// <summary>
/// The Development demo organisation (ADR-011): demo users are keyed by their Keycloak ids, and a user created
/// earlier under a `dotnet user-jwts` subject ("alice") is re-linked, keeping its id and positions.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class DemoOrganizationSeederTests(ForgeSuiteApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private const string AliceKeycloakId = "de000000-0000-4000-8000-000000000001";

    [Fact]
    public async Task Seeding_ReLinksALegacyDevTokenUser_AndIsSafeToRunTwice()
    {
        var admin = factory.CreateClientAs($"seed-admin-{Guid.NewGuid():N}", "Admin");
        var legacy = await (await admin.PostAsJsonAsync("/api/users", new { externalSubjectId = "alice", displayName = "Alice (legacy)" }))
            .Content.ReadFromJsonAsync<UserDto>(Json);

        await factory.Services.SeedDemoOrganizationAsync();
        await factory.Services.SeedDemoOrganizationAsync(); // idempotent

        var users = await admin.GetFromJsonAsync<List<UserDto>>("/api/users", Json);
        var alice = Assert.Single(users!, u => u.ExternalSubjectId == AliceKeycloakId);
        Assert.Equal(legacy!.Id, alice.Id);                              // the same person, not a second Alice
        Assert.DoesNotContain(users!, u => u.ExternalSubjectId == "alice"); // the old subject is gone

        var assignments = await admin.GetFromJsonAsync<List<AssignmentDto>>($"/api/org/assignments?userId={alice.Id}", Json);
        Assert.Single(assignments!);                                     // Infra Engineer, assigned once despite two runs
        Assert.Single(users!, u => u.ExternalSubjectId == "de000000-0000-4000-8000-000000000005"); // erin, created fresh
        Assert.Single(users!, u => u.ExternalSubjectId == "de000000-0000-4000-8000-000000000008"); // grace, the inventory operator
        Assert.Single(users!, u => u.ExternalSubjectId == "de000000-0000-4000-8000-000000000009"); // heidi, support engineer
        Assert.Single(users!, u => u.ExternalSubjectId == "de000000-0000-4000-8000-000000000010"); // ivan, support lead
    }
}
