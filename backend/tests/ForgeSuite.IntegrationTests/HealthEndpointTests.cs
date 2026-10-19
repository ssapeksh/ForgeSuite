using System.Net;
using ForgeSuite.BuildingBlocks.Http;

namespace ForgeSuite.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class HealthEndpointTests(ForgeSuiteApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task HealthEndpoints_ReturnOk(string path)
    {
        var response = await _client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Response_EchoesSuppliedCorrelationId()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Add(CorrelationIdMiddleware.HeaderName, "test-correlation-123");

        var response = await _client.SendAsync(request);

        Assert.Equal("test-correlation-123",
            response.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single());
    }

    [Fact]
    public async Task Response_ReplacesUnsafeCorrelationId()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.TryAddWithoutValidation(CorrelationIdMiddleware.HeaderName, "bad value <script>");

        var response = await _client.SendAsync(request);

        var echoed = response.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single();
        Assert.NotEqual("bad value <script>", echoed);
        Assert.Matches("^[a-f0-9]{32}$", echoed);
    }
}
