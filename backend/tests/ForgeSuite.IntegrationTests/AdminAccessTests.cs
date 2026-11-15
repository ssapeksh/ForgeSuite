using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.FlowForge.Api.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.IntegrationTests;

/// <summary>
/// Admin holds every role's permissions (decision 2026-11-15, ADR-001 amendment), listed explicitly on each gate rather
/// than by a global bypass. What Admin still can't do is not a role question: approving needs the step's position, and
/// nobody approves their own request (ADR-010).
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AdminAccessTests(ForgeSuiteApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    [Fact]
    public void EveryRoleGatedEndpoint_LetsAdminIn()
    {
        factory.CreateClient(); // starts the host, so its endpoints exist
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<ControllerActionDescriptor>() is not null)
            .ToList();

        // Several [Authorize(Roles = …)] on one endpoint (class and action) must ALL pass, so each list needs Admin.
        var gated = endpoints
            .SelectMany(e => e.Metadata.GetOrderedMetadata<IAuthorizeData>()
                .Where(a => !string.IsNullOrWhiteSpace(a.Roles))
                .Select(a => (Route: $"{string.Join(",", e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])} /{e.RoutePattern.RawText}",
                    Roles: a.Roles!.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))))
            .ToList();

        Assert.True(gated.Count > 40, $"Expected the role-gated endpoints, found {gated.Count}"); // the test must look at something
        var withoutAdmin = gated.Where(g => !g.Roles.Contains(Roles.Admin)).Select(g => $"{g.Route} ({string.Join(",", g.Roles)})").ToList();
        Assert.True(withoutAdmin.Count == 0, "Role gates without Admin:\n" + string.Join("\n", withoutAdmin));
    }

    [Fact]
    public async Task AnAdminWithNoOtherRole_RaisesAndEditsRequests_ButSubmittingStillNeedsAPosition()
    {
        var admin = factory.CreateClientAs($"admin-only-{Guid.NewGuid():N}", Roles.Admin);

        var created = await admin.PostAsJsonAsync("/api/requests", new { title = "Admin's laptop", description = "Raised by an admin" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var draft = (await created.Content.ReadFromJsonAsync<RequestResponseDto>(Json))!;

        var edit = new HttpRequestMessage(HttpMethod.Put, $"/api/requests/{draft.Id}")
        {
            Content = JsonContent.Create(new { title = "Admin's laptop (16 GB)", description = "Raised by an admin" }),
        };
        edit.Headers.TryAddWithoutValidation("If-Match", draft.ETag);
        Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(edit)).StatusCode);

        // Past the role gate, the organisation rules still apply: no position, nobody to route it to.
        var submit = await admin.PostAsync($"/api/requests/{draft.Id}/submit", null);
        Assert.Equal(HttpStatusCode.Conflict, submit.StatusCode);
        using var problem = JsonDocument.Parse(await submit.Content.ReadAsStringAsync());
        Assert.Equal("request.no_assignment", problem.RootElement.GetProperty("code").GetString());
    }
}
