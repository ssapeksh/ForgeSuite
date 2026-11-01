using System.Text.Json;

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
