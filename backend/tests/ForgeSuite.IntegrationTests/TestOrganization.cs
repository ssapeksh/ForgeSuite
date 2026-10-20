using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.Core.Api.Contracts;

namespace ForgeSuite.IntegrationTests;

/// <summary>
/// Builds a small, unique organisation through the real admin API, so each test has its own hierarchy
/// in the shared test database:  Engineer → Team Lead → Manager (each position optional to fill).
/// </summary>
public sealed class TestOrganization
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly ForgeSuiteApiFactory _factory;
    private readonly HttpClient _admin;
    private readonly string _suffix = Guid.NewGuid().ToString("N")[..8];

    private TestOrganization(ForgeSuiteApiFactory factory)
    {
        _factory = factory;
        _admin = factory.CreateClientAs($"admin-{_suffix}", Roles.Admin);
    }

    /// <summary>A client with the Admin role, for setting up flows and rules.</summary>
    public HttpClient Admin => _admin;

    /// <summary>Unique per organisation; use it to keep flow keys and codes apart between tests.</summary>
    public string Suffix => _suffix;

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

    /// <summary>An extra position, in this organisation's department unless another is given.</summary>
    public async Task<int> AddPositionAsync(string title, int rank, int? reportsTo = null, int? departmentId = null) =>
        (await PostAsync<PositionDto>("/api/org/positions",
            new { departmentId = departmentId ?? DepartmentId, title, rank, reportsToPositionId = reportsTo })).Id;

    /// <summary>A department under this organisation's department, or a separate top-level one.</summary>
    public async Task<int> AddDepartmentAsync(string name, bool underThisDepartment)
    {
        var code = $"{name[..Math.Min(name.Length, 4)].ToUpperInvariant()}-{_suffix}";
        return (await PostAsync<DepartmentDto>("/api/org/departments",
            new { code, name = $"{name} {_suffix}", parentDepartmentId = underThisDepartment ? DepartmentId : (int?)null })).Id;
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
