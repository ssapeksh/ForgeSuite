using System.Text.RegularExpressions;
using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.Modules.StockPilot.Domain;

/// <summary>
/// SKUs and warehouse codes are identifiers people type, print on labels and send to other systems. Normalised to one
/// spelling (trimmed, upper case) so "lap-001 " and "LAP-001" can't become two products; letters, digits and hyphens only.
/// </summary>
internal static partial class CatalogCode
{
    public static string Normalize(string? raw, int maxLength, string errorCode, string what)
    {
        var code = (raw ?? string.Empty).Trim().ToUpperInvariant();
        if (code.Length < 2 || code.Length > maxLength || !Allowed().IsMatch(code))
            throw new DomainValidationException(errorCode,
                $"The {what} must be 2–{maxLength} characters: letters A–Z, digits and hyphens (e.g. LAP-001).");
        return code;
    }

    [GeneratedRegex("^[A-Z0-9]+(-[A-Z0-9]+)*$")]
    private static partial Regex Allowed();
}
