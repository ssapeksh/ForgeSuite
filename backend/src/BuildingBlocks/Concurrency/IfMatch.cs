using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.BuildingBlocks.Concurrency;

/// <summary>
/// Entity tags for optimistic concurrency (ADR-004): the row's SQL Server rowversion, base64-encoded, in quotes.
/// Clients treat it as opaque and send it back in If-Match.
/// </summary>
public static class EntityTag
{
    public static string Format(byte[] rowVersion) => $"\"{Convert.ToBase64String(rowVersion)}\"";

    /// <summary>For rows versioned by a counter the domain keeps instead of a rowversion (AppUser, ADR-012).</summary>
    public static string Format(int version) => $"\"v{version}\"";
}

/// <summary>
/// A parsed If-Match header (RFC 9110 §13.1.1): "*" or a comma-separated list of entity tags. If-Match uses strong
/// comparison, so weak tags (W/"…") never match. Lenient about one thing: a single unquoted tag is accepted,
/// because people copy the value without its quotes.
/// </summary>
public sealed class IfMatch
{
    private readonly HashSet<string> _tags;

    private IfMatch(bool matchesAny, HashSet<string> tags)
    {
        MatchesAny = matchesAny;
        _tags = tags;
    }

    /// <summary>"*": any current version will do (the resource just has to exist).</summary>
    public bool MatchesAny { get; }

    /// <summary>Null when the header is absent or empty.</summary>
    public static IfMatch? Parse(string? header)
    {
        if (string.IsNullOrWhiteSpace(header))
            return null;

        var trimmed = header.Trim();
        if (trimmed == "*")
            return new IfMatch(matchesAny: true, []);

        var tags = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in trimmed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.StartsWith("W/", StringComparison.Ordinal))
                continue; // weak: can't satisfy If-Match
            if (part.Length >= 2 && part[0] == '"' && part[^1] == '"')
                tags.Add(part);
            else if (!part.Contains('"'))
                tags.Add($"\"{part}\"");
            else
                throw new DomainValidationException("concurrency.if_match_invalid", $"'{part}' isn't a valid entity tag; send the ETag exactly as returned.");
        }

        return new IfMatch(matchesAny: false, tags);
    }

    public bool Matches(string currentEntityTag) => MatchesAny || _tags.Contains(currentEntityTag);
}
