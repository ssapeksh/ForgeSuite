using System.Text.Json;
using System.Text.Json.Nodes;

namespace ForgeSuite.IntegrationTests;

/// <summary>
/// The web client's TypeScript types are generated from /openapi/v1.json, so the document must describe what the API
/// actually sends (ISSUE-032): enums as their names, numbers as numbers.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class OpenApiDocumentTests(ForgeSuiteApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Enums_AreDescribedAsTheirNames()
    {
        var schemas = await GetSchemasAsync();

        // .NET lists the names without a "type"; generators read the values as a string union. Before the fix this
        // schema was just { "type": "integer" }.
        var userStatus = schemas.GetProperty("UserStatus");
        Assert.DoesNotContain("integer", userStatus.TryGetProperty("type", out var type) ? type.ToString() : "");
        Assert.Equal(["Pending", "Active", "Rejected", "Deactivated"],
            userStatus.GetProperty("enum").EnumerateArray().Select(x => x.GetString()));
    }

    [Fact]
    public async Task Numbers_AreNeverDescribedAsStrings()
    {
        var schemas = await GetSchemasAsync();

        var offenders = (
            from schema in schemas.EnumerateObject()
            where schema.Value.TryGetProperty("properties", out _)
            from property in schema.Value.GetProperty("properties").EnumerateObject()
            where property.Value.TryGetProperty("format", out var format)
                  && format.GetString() is "int32" or "int64" or "double" or "float"
                  && property.Value.GetProperty("type").ToString().Contains("string")
            select $"{schema.Name}.{property.Name}").ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public async Task StockCommands_DescribeTheRequiredIdempotencyKey()
    {
        using var document = await GetDocumentAsync();
        var paths = document.RootElement.GetProperty("paths");

        static JsonElement? Header(JsonElement operation) =>
            operation.TryGetProperty("parameters", out var parameters)
                ? parameters.EnumerateArray().Cast<JsonElement?>().FirstOrDefault(p => p!.Value.GetProperty("name").GetString() == "Idempotency-Key")
                : null;

        foreach (var command in new[] { "receipts", "issues", "adjustments" })
        {
            var header = Header(paths.GetProperty($"/api/inventory/{command}").GetProperty("post"));
            Assert.NotNull(header);
            Assert.Equal("header", header.Value.GetProperty("in").GetString());
            Assert.True(header.Value.GetProperty("required").GetBoolean());
        }

        Assert.Null(Header(paths.GetProperty("/api/inventory/balances").GetProperty("get")));
    }

    /// <summary>Gate 2: every operation that needs sign-in says it can answer 401 and 403; /api/users/me can't be 403.</summary>
    [Fact]
    public async Task ProtectedOperations_DescribeUnauthorizedAndForbidden()
    {
        using var document = await GetDocumentAsync();

        var operations = (
            from path in document.RootElement.GetProperty("paths").EnumerateObject()
            from operation in path.Value.EnumerateObject()
            let responses = operation.Value.GetProperty("responses")
            select (Name: $"{operation.Name.ToUpperInvariant()} {path.Name}", Has401: responses.TryGetProperty("401", out _),
                Has403: responses.TryGetProperty("403", out _))).ToList();

        Assert.NotEmpty(operations);
        Assert.Empty(operations.Where(o => !o.Has401).Select(o => o.Name));
        Assert.Equal(["GET /api/users/me"], operations.Where(o => !o.Has403).Select(o => o.Name));
    }

    /// <summary>
    /// The contract snapshot (ISSUE-041): frontend/openapi.json must equal what the API serves, so the web client's
    /// generated types can't silently fall behind. CI's frontend job checks schema.d.ts against the same file.
    /// </summary>
    [Fact]
    public async Task ServedDocument_MatchesTheCommittedSnapshot()
    {
        using var document = await GetDocumentAsync();
        var served = JsonNode.Parse(document.RootElement.GetRawText())!.AsObject();
        served.Remove("servers"); // where it happens to be served from isn't part of the contract
        var snapshot = JsonNode.Parse(await File.ReadAllTextAsync(SnapshotPath()));

        Assert.True(JsonNode.DeepEquals(served, snapshot),
            "The API's OpenAPI document no longer matches frontend/openapi.json. Run the API, then in "
            + @"S:\Project\ForgeSuite\frontend run `npm run gen:api`, and commit openapi.json and src/api/schema.d.ts with the change.");
    }

    /// <summary>
    /// ADR-018 (decision 7a): partners get their own document with the X-Api-Key scheme and the 401/403/429 answers;
    /// the web app's document never lists an external endpoint.
    /// </summary>
    [Fact]
    public async Task TheExternalApi_HasItsOwnDocument_AndIsNotInTheWebAppsOne()
    {
        using var v1 = await GetDocumentAsync();
        Assert.DoesNotContain(v1.RootElement.GetProperty("paths").EnumerateObject(), p => p.Name.StartsWith("/external", StringComparison.Ordinal));

        var response = await _client.GetAsync("/openapi/external.json");
        response.EnsureSuccessStatusCode();
        using var external = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = external.RootElement;

        var scheme = root.GetProperty("components").GetProperty("securitySchemes").GetProperty("ApiKey");
        Assert.Equal(("apiKey", "header", "X-Api-Key"),
            (scheme.GetProperty("type").GetString(), scheme.GetProperty("in").GetString(), scheme.GetProperty("name").GetString()));
        Assert.True(root.GetProperty("security")[0].TryGetProperty("ApiKey", out _));

        var paths = root.GetProperty("paths");
        Assert.Equal(["/external/v1/stock/balances", "/external/v1/usage", "/external/v1/whoami"], paths.EnumerateObject().Select(p => p.Name).Order());
        foreach (var path in paths.EnumerateObject())
        {
            var responses = path.Value.GetProperty("get").GetProperty("responses");
            Assert.True(responses.TryGetProperty("401", out _) && responses.TryGetProperty("429", out _), path.Name);
        }

        Assert.True(paths.GetProperty("/external/v1/stock/balances").GetProperty("get").GetProperty("responses").TryGetProperty("403", out _));
        Assert.False(paths.GetProperty("/external/v1/whoami").GetProperty("get").GetProperty("responses").TryGetProperty("403", out _));
    }

    private static string SnapshotPath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "frontend", "openapi.json");
            if (File.Exists(candidate))
                return candidate;
        }

        throw new FileNotFoundException("frontend/openapi.json wasn't found above the test output folder.");
    }

    private async Task<JsonDocument> GetDocumentAsync()
    {
        var response = await _client.GetAsync("/openapi/v1.json");
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private async Task<JsonElement> GetSchemasAsync()
    {
        using var document = await GetDocumentAsync();
        return document.RootElement.GetProperty("components").GetProperty("schemas").Clone();
    }
}
