namespace ForgeSuite.Modules.DevGate.Domain;

/// <summary>
/// One external API call by an accepted key (P4-3, DB design §7). Telemetry, not billing: written in batches, so a
/// crash can lose the last seconds (ADR-018 §Usage). The route is its template, never the raw URL, so nothing a caller
/// put in the path or query string is stored. Kept 90 days, then purged.
/// </summary>
public sealed class ApiUsageRecord
{
    public const int HttpMethodMaxLength = 10;
    public const int RouteTemplateMaxLength = 200;

    private ApiUsageRecord()
    {
        HttpMethod = string.Empty;
        RouteTemplate = string.Empty;
    }

    public ApiUsageRecord(Guid apiClientId, Guid? apiCredentialId, string httpMethod, string routeTemplate, int statusCode, int durationMs,
        DateTimeOffset occurredAtUtc)
    {
        ApiClientId = apiClientId;
        ApiCredentialId = apiCredentialId;
        HttpMethod = httpMethod.Length > HttpMethodMaxLength ? httpMethod[..HttpMethodMaxLength] : httpMethod;
        RouteTemplate = routeTemplate.Length > RouteTemplateMaxLength ? routeTemplate[..RouteTemplateMaxLength] : routeTemplate;
        StatusCode = statusCode;
        DurationMs = Math.Max(0, durationMs);
        Units = UnitsFor(statusCode);
        OccurredAtUtc = occurredAtUtc;
    }

    public long Id { get; private set; }
    public Guid ApiClientId { get; private set; }
    public Guid? ApiCredentialId { get; private set; }
    public string HttpMethod { get; private set; }
    public string RouteTemplate { get; private set; }
    public int StatusCode { get; private set; }
    public int DurationMs { get; private set; }

    /// <summary>What the call counts towards the plan's quota.</summary>
    public int Units { get; private set; }

    public DateTimeOffset OccurredAtUtc { get; private set; }

    /// <summary>
    /// Every served call counts 1, whatever its status; a call refused by the rate limit (429) counts 0, so a client
    /// hammering past its limit doesn't look like heavy use (P4-3 decision 4a). Reports still show the 429s.
    /// </summary>
    public static int UnitsFor(int statusCode) => statusCode == 429 ? 0 : 1;
}

/// <summary>The quota period (P4-3 decision 8a): the calendar month in UTC.</summary>
public static class UsagePeriod
{
    public static DateTimeOffset MonthStart(DateTimeOffset now)
    {
        var utc = now.ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, 1, 0, 0, 0, TimeSpan.Zero);
    }

    /// <summary>Share of the quota used, to one decimal; null when the plan is unlimited.</summary>
    public static decimal? PercentUsed(long units, long? monthlyQuota) =>
        monthlyQuota is > 0 ? Math.Round(units * 100m / monthlyQuota.Value, 1, MidpointRounding.AwayFromZero) : null;
}
