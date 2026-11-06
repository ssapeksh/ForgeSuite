using System.Text.RegularExpressions;
using ForgeSuite.Modules.DevGate.Domain;

namespace DevGate.UnitTests;

/// <summary>ADR-006: the key format, hashing with a pepper, constant-time verification.</summary>
public sealed partial class ApiKeyFormatTests
{
    private const string Pepper = "unit-test-pepper-0123456789abcdef0123";

    [GeneratedRegex("^fsk_[0-9A-Za-z]{12}_[0-9A-Za-z_-]{43}$")]
    private static partial Regex KeyShape();

    [Fact]
    public void AGeneratedKey_HasTheDocumentedShape_AndOnlyItsHashIsKept()
    {
        var key = ApiKeyFormat.Generate(Pepper);

        Assert.Matches(KeyShape(), key.Plaintext);
        Assert.True(ApiKeyFormat.TryParse(key.Plaintext, out var keyId, out var secret));
        Assert.Equal(key.KeyId, keyId);
        Assert.Equal(32, key.SecretHash.Length); // HMAC-SHA256
        Assert.Equal(secret[^4..], key.Hint);
        Assert.True(ApiKeyFormat.Verify(secret, key.SecretHash, Pepper));
    }

    [Fact]
    public void KeysAreRandom_NoTwoAlike()
    {
        var keys = Enumerable.Range(0, 200).Select(_ => ApiKeyFormat.Generate(Pepper)).ToList();

        Assert.Equal(200, keys.Select(k => k.KeyId).Distinct().Count());
        Assert.Equal(200, keys.Select(k => k.Plaintext).Distinct().Count());
    }

    [Fact]
    public void VerifyFails_ForAnotherSecret_OrAnotherPepper()
    {
        var key = ApiKeyFormat.Generate(Pepper);
        ApiKeyFormat.TryParse(key.Plaintext, out _, out var secret);
        var tampered = (secret![0] == 'A' ? 'B' : 'A') + secret[1..];

        Assert.False(ApiKeyFormat.Verify(tampered, key.SecretHash, Pepper));
        // A stolen database without the pepper is useless for checking guesses.
        Assert.False(ApiKeyFormat.Verify(secret, key.SecretHash, "another-pepper-0123456789abcdef0123456"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("fsk_short_abc")]
    [InlineData("sk_ABCDEFGHIJKL_0123456789012345678901234567890123456789012")] // wrong prefix
    [InlineData("fsk_ABCDEFGHIJK!_012345678901234567890123456789012345678901")]  // not base62
    [InlineData("fsk_ABCDEFGHIJKLM012345678901234567890123456789012345678901")] // no separator
    [InlineData("fsk_ABCDEFGHIJKL_01234567890123456789012345678901234567890 ")] // trailing space
    public void Parse_RejectsAnythingNotExactlyTheFormat(string? presented) =>
        Assert.False(ApiKeyFormat.TryParse(presented, out _, out _));

    [Fact]
    public void AShortPepper_IsAProgrammingError() =>
        Assert.Throws<ArgumentException>(() => ApiKeyFormat.Generate("too-short"));

    [Fact]
    public void TheDisplay_ShowsIdAndHintOnly() =>
        Assert.Equal("fsk_ABCDEFGHIJKL_…wxyz", ApiKeyFormat.Display("ABCDEFGHIJKL", "wxyz"));
}
