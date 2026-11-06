using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace ForgeSuite.Modules.DevGate.Domain;

/// <summary>A freshly generated key: the plaintext (shown once), its public id, and what is stored.</summary>
public sealed record GeneratedKey(string Plaintext, string KeyId, byte[] SecretHash, string Hint);

/// <summary>
/// API key format and hashing (ADR-006). A key looks like <c>fsk_{keyId}_{secret}</c>:
/// <list type="bullet">
/// <item><c>keyId</c>: 12 random base62 characters, public, the indexed lookup ("which key is this?");</item>
/// <item><c>secret</c>: 32 random bytes (256 bits) from <see cref="RandomNumberGenerator"/>, base64url (43 characters).</item>
/// </list>
/// Only <c>HMAC-SHA256(secret)</c> keyed with a server-side pepper is stored, and checked with a constant-time
/// comparison. A slow password hash (bcrypt, Argon2) buys nothing for 256 random bits and costs time on every request;
/// the pepper means a stolen database alone can't be used to test guesses.
/// </summary>
public static class ApiKeyFormat
{
    public const string Prefix = "fsk_";
    public const int KeyIdLength = 12;
    public const int SecretBytes = 32;
    public const int HintLength = 4;
    public const int MinPepperLength = 32;

    private const string Base62 = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
    private static readonly int SecretLength = Base64UrlLength(SecretBytes);

    public static GeneratedKey Generate(string pepper)
    {
        var keyId = RandomNumberGenerator.GetString(Base62, KeyIdLength);
        var secret = Base64Url(RandomNumberGenerator.GetBytes(SecretBytes));
        return new GeneratedKey($"{Prefix}{keyId}_{secret}", keyId, Hash(secret, pepper), secret[^HintLength..]);
    }

    /// <summary>Splits a presented key into its id and secret; false for anything that isn't exactly the format.</summary>
    public static bool TryParse(string? presented, [NotNullWhen(true)] out string? keyId, [NotNullWhen(true)] out string? secret)
    {
        keyId = secret = null;
        if (presented is null || presented.Length != Prefix.Length + KeyIdLength + 1 + SecretLength
            || !presented.StartsWith(Prefix, StringComparison.Ordinal) || presented[Prefix.Length + KeyIdLength] != '_')
            return false;

        var id = presented.Substring(Prefix.Length, KeyIdLength);
        var rest = presented[(Prefix.Length + KeyIdLength + 1)..];
        if (!id.All(Base62.Contains) || !rest.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            return false;

        (keyId, secret) = (id, rest);
        return true;
    }

    public static byte[] Hash(string secret, string pepper)
    {
        if (pepper.Length < MinPepperLength)
            throw new ArgumentException($"The pepper must be at least {MinPepperLength} characters.", nameof(pepper));
        return HMACSHA256.HashData(Encoding.UTF8.GetBytes(pepper), Encoding.UTF8.GetBytes(secret));
    }

    /// <summary>Constant time: how long it takes says nothing about how much of the secret matched.</summary>
    public static bool Verify(string secret, byte[] storedHash, string pepper) =>
        CryptographicOperations.FixedTimeEquals(Hash(secret, pepper), storedHash);

    /// <summary>How a key is shown after it was issued: its id and the last characters of the secret, never more.</summary>
    public static string Display(string keyId, string hint) => $"{Prefix}{keyId}_…{hint}";

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static int Base64UrlLength(int bytes) => (int)Math.Ceiling(bytes * 4 / 3.0);
}
