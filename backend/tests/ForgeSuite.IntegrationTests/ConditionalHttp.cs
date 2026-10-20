using System.Net.Http.Json;

namespace ForgeSuite.IntegrationTests;

/// <summary>Sending requests with an If-Match header (ADR-004).</summary>
public static class ConditionalHttp
{
    public static Task<HttpResponseMessage> SendAsync(this HttpClient client, HttpMethod method, string url, object? body, string? ifMatch)
    {
        var message = new HttpRequestMessage(method, url);
        if (body is not null)
            message.Content = JsonContent.Create(body);
        if (ifMatch is not null)
            message.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        return client.SendAsync(message);
    }

    public static Task<HttpResponseMessage> PutAsync(this HttpClient client, string url, object body, string? ifMatch) =>
        client.SendAsync(HttpMethod.Put, url, body, ifMatch);

    public static Task<HttpResponseMessage> PostAsync(this HttpClient client, string url, string? ifMatch) =>
        client.SendAsync(HttpMethod.Post, url, null, ifMatch);
}
