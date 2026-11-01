using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.BuildingBlocks.Idempotency;

/// <summary>The Idempotency-Key header (ADR-005, after the IETF httpapi draft): the rules for a valid key.</summary>
public static class IdempotencyKey
{
    public const string HeaderName = "Idempotency-Key";

    /// <summary>Set on a response that was replayed from an earlier request with the same key.</summary>
    public const string ReplayedHeaderName = "Idempotent-Replayed";

    /// <summary>
    /// The key, or 400 when it's missing or not 1–100 printable ASCII characters. Any unique string works;
    /// a new UUID per user action is the usual choice.
    /// </summary>
    public static string Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new DomainValidationException("idempotency.key_required",
                $"Send an {HeaderName} header (e.g. a new UUID per action), so a retry of this request can't be applied twice.");

        if (value.Length > IdempotencyRecord.KeyMaxLength || value.Any(c => c is < '!' or > '~'))
            throw new DomainValidationException("idempotency.key_invalid",
                $"{HeaderName} must be 1 to {IdempotencyRecord.KeyMaxLength} printable ASCII characters without spaces.");

        return value;
    }
}
