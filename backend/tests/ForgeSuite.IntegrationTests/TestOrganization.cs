using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.Core.Api.Contracts;

namespace ForgeSuite.IntegrationTests;

/// <summary>
/// Builds a small, unique organisation through the real admin API, so each test has its own hierarchy
/// in the shared test database:  Engineer → Team Lead → Manager (each position optional to fill).
/// </summary>
public sealed class TestOrganization
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ForgeSuiteApiFactory _factory;
    private readonly HttpClient _admin;
    private readonly string _suffix = Guid.NewGuid().ToString("N")[..8];

    private TestOrganization(ForgeSuiteApiFactory factory)
    {
        _factory = factory;
        _admin = factory.CreateClientAs($"admin-{_suffix}", Roles.Admin);
    }

    public int DepartmentId { get; private set; }
    public int Engineer { get; private set; }
    public int TeamLead { get; private set; }
    public int Manager { get; private set; }

    public static async Task<TestOrganization> CreateAsync(ForgeSuiteApiFactory factory)
    {
        var org = new TestOrganization(factory);
        var department = await org.PostAsync<DepartmentDto>("/api/org/departments", new { code = $"T-{org._suffix}", name = $"Test {org._suffix}" });
        org.DepartmentId = department.Id;
        org.Manager = (await org.PostAsync<PositionDto>("/api/org/positions", new { departmentId = department.Id, title = "Manager", rank = 30 })).Id;
        org.TeamLead = (await org.PostAsync<PositionDto>("/api/org/positions",
            new { departmentId = department.Id, title = "Team Lead", rank = 20, reportsToPositionId = org.Manager })).Id;
        org.Engineer = (await org.PostAsync<PositionDto>("/api/org/positions",
            new { departmentId = department.Id, title = "Engineer", rank = 10, reportsToPositionId = org.TeamLead })).Id;
        return org;
    }

    /// <summary>Pre-provisions a user holding <paramref name="positionIds"/> (first = primary); returns their `sub`.</summary>
    public async Task<string> PersonAsync(string name, params int[] positionIds)
    {
        var subject = $"{name}-{_suffix}";
        var user = await PostAsync<UserDto>("/api/users", new { externalSubjectId = subject, displayName = subject });
        foreach (var positionId in positionIds)
            await PostAsync<AssignmentDto>("/api/org/assignments", new { userId = user.Id, positionId });
        return subject;
    }

    /// <summary>A client for <paramref name="subject"/> with the Requester role (needed to create and submit).</summary>
    public HttpClient ClientFor(string subject) => _factory.CreateClientAs(subject, Roles.Requester);

    private async Task<T> PostAsync<T>(string url, object body)
    {
        var response = await _admin.PostAsJsonAsync(url, body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{url} → {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }
}
