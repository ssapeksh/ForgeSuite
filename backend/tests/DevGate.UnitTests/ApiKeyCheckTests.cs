using ForgeSuite.Modules.DevGate.Domain;

namespace DevGate.UnitTests;

/// <summary>P4-2 (ADR-018): when a presented key is accepted, and which reason the log gets when it isn't.</summary>
public sealed class ApiKeyCheckTests
{
    private const string Pepper = "unit-test-pepper-0123456789abcdef0123";
    private static readonly DateTimeOffset Now = new(2026, 11, 6, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Admin = Guid.NewGuid();

    private readonly GeneratedKey _key = ApiKeyFormat.Generate(Pepper);

    private ApiCredential Credential(DateTimeOffset? expires = null) =>
        ApiCredential.Issue(Guid.NewGuid(), _key, expires ?? Now.AddDays(365), Admin, Now.AddDays(-1));

    private string Secret => _key.Plaintext[^43..];

    private static KeyRefusal? Check(ApiCredential? credential, string secret, DateTimeOffset at, bool clientIsActive = true, bool hasPlan = true) =>
        ApiKeyCheck.Check(credential, clientIsActive, hasPlan, secret, Pepper, at);

    [Fact]
    public void AKnownKey_WithItsSecret_IsAccepted() =>
        Assert.Null(Check(Credential(), Secret, Now));

    [Fact]
    public void AnUnknownKey_OrTheWrongSecret_IsRefused()
    {
        Assert.Equal(KeyRefusal.UnknownKey, Check(null, Secret, Now));
        Assert.Equal(KeyRefusal.WrongSecret, Check(Credential(), Secret[..^1] + (Secret[^1] == 'A' ? 'B' : 'A'), Now));
        Assert.Equal(KeyRefusal.WrongSecret, Check(Credential(), ApiKeyFormat.Generate(Pepper).Plaintext[^43..], Now));
    }

    [Fact]
    public void TheSecretIsCheckedFirst_SoAKeysStateIsOnlyReportedToItsHolder()
    {
        var revoked = Credential();
        revoked.Revoke(Admin, "Leaked", Now);

        Assert.Equal(KeyRefusal.Revoked, Check(revoked, Secret, Now));
        Assert.Equal(KeyRefusal.WrongSecret, Check(revoked, "not-the-secret-but-forty-three-characters-x", Now, clientIsActive: false));
    }

    [Fact]
    public void AKey_StopsAtItsExpiry_ToTheTick()
    {
        var key = Credential(expires: Now.AddDays(1));

        Assert.Null(Check(key, Secret, Now.AddDays(1).AddTicks(-1)));
        Assert.Equal(KeyRefusal.Expired, Check(key, Secret, Now.AddDays(1)));
    }

    [Fact]
    public void ARotatedKey_WorksThroughItsGracePeriod_ThenIsExpired()
    {
        var old = Credential();
        var replacement = ApiCredential.Issue(old.ApiClientId, ApiKeyFormat.Generate(Pepper), Now.AddDays(365), Admin, Now);
        old.RotateTo(replacement, TimeSpan.FromHours(24), Now);

        Assert.Null(Check(old, Secret, Now.AddHours(23)));
        Assert.Equal(KeyRefusal.Expired, Check(old, Secret, Now.AddHours(24)));
    }

    [Fact]
    public void AGoodKey_OfADeactivatedClient_OrWithoutAPlan_IsRefused()
    {
        Assert.Equal(KeyRefusal.ClientInactive, Check(Credential(), Secret, Now, clientIsActive: false));
        Assert.Equal(KeyRefusal.NoPlan, Check(Credential(), Secret, Now, hasPlan: false));
    }
}
