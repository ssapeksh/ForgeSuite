using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.DevGate.Domain;

namespace DevGate.UnitTests;

/// <summary>P4-1: the key lifecycle (revoke, rotate with grace, expiry) and a client's scopes and plans.</summary>
public sealed class ClientAndKeyLifecycleTests
{
    private const string Pepper = "unit-test-pepper-0123456789abcdef0123";
    private static readonly DateTimeOffset Now = new(2026, 11, 6, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Admin = Guid.NewGuid();
    private static readonly SubscriptionPlan Free = new(1, "FREE", "Free", 1, 10_000);
    private static readonly SubscriptionPlan Standard = new(2, "STANDARD", "Standard", 2, 1_000_000);

    private readonly FixedTimeProvider _clock = new(Now);

    private static ApiCredential NewKey(Guid clientId, DateTimeOffset? expires = null) =>
        ApiCredential.Issue(clientId, ApiKeyFormat.Generate(Pepper), expires ?? Now.AddDays(365), Admin, Now);

    // ---------- keys ----------

    [Fact]
    public void ANewKey_IsActive_UntilItExpires()
    {
        var key = NewKey(Guid.NewGuid(), Now.AddDays(30));

        Assert.True(key.IsUsableAt(Now.AddDays(29)));
        Assert.Equal(CredentialStatus.Active, key.StatusAt(Now));
        Assert.False(key.IsUsableAt(Now.AddDays(30)));
        Assert.Equal(CredentialStatus.Expired, key.StatusAt(Now.AddDays(31)));
    }

    [Fact]
    public void AnExpiryInThePast_IsRefused() =>
        Assert.Equal("key.expiry_invalid",
            Assert.Throws<DomainValidationException>(() => ApiCredential.Issue(Guid.NewGuid(), ApiKeyFormat.Generate(Pepper), Now, Admin, Now)).Code);

    [Fact]
    public void Revoke_StopsTheKeyAtOnce_AndOnlyOnce()
    {
        var key = NewKey(Guid.NewGuid());

        key.Revoke(Admin, "  Leaked in a log  ", Now);

        Assert.False(key.IsUsableAt(Now));
        Assert.Equal((CredentialStatus.Revoked, "Leaked in a log", (Guid?)Admin), (key.StatusAt(Now), key.RevokeReason, key.RevokedBy));
        Assert.Equal("key.already_revoked", Assert.Throws<DomainRuleViolationException>(() => key.Revoke(Admin, null, Now)).Code);
    }

    [Fact]
    public void Rotate_KeepsTheOldKeyWorking_ForTheGracePeriod()
    {
        var client = Guid.NewGuid();
        var old = NewKey(client);
        var replacement = NewKey(client);

        old.RotateTo(replacement, TimeSpan.FromHours(24), Now);

        Assert.Equal(replacement.Id, old.ReplacedByCredentialId);
        Assert.Equal(CredentialStatus.Retiring, old.StatusAt(Now.AddHours(23)));
        Assert.True(old.IsUsableAt(Now.AddHours(23)));
        Assert.False(old.IsUsableAt(Now.AddHours(24)));
        Assert.Equal("key.already_rotated",
            Assert.Throws<DomainRuleViolationException>(() => old.RotateTo(NewKey(client), TimeSpan.FromHours(1), Now)).Code);
    }

    [Fact]
    public void Rotate_NeverExtendsAKeysLife()
    {
        var client = Guid.NewGuid();
        var old = NewKey(client, Now.AddHours(2));

        old.RotateTo(NewKey(client), TimeSpan.FromHours(24), Now);

        Assert.Equal(Now.AddHours(2), old.ExpiresAtUtc); // its own expiry came first
    }

    [Fact]
    public void ADeadKey_CantBeRotated()
    {
        var client = Guid.NewGuid();
        var revoked = NewKey(client);
        revoked.Revoke(Admin, null, Now);

        Assert.Equal("key.not_usable", Assert.Throws<DomainRuleViolationException>(() => revoked.RotateTo(NewKey(client), TimeSpan.Zero, Now)).Code);
    }

    // ---------- clients ----------

    private ApiClient NewClient() => ApiClient.Register("Partner shop", null, Guid.NewGuid(), "dev@partner.example", Free, _clock);

    [Fact]
    public void AClient_StartsActive_OnItsPlan()
    {
        var client = NewClient();

        Assert.True(client.IsActive);
        Assert.Equal(Free.Id, Assert.Single(client.Subscriptions).SubscriptionPlanId);
    }

    [Fact]
    public void ChangingPlan_EndsTheOldOneNow_SoExactlyOneIsActive()
    {
        var client = NewClient();
        _clock.Advance(TimeSpan.FromDays(10));

        client.ChangePlan(Standard, _clock);

        Assert.Equal(Standard.Id, client.ActiveSubscription!.SubscriptionPlanId);
        var ended = client.Subscriptions.Single(s => !s.IsActive);
        Assert.Equal(Now.AddDays(10), ended.EndsAtUtc);
        Assert.Equal("client.plan_unchanged", Assert.Throws<DomainRuleViolationException>(() => client.ChangePlan(Standard, _clock)).Code);
    }

    [Fact]
    public void SetScopes_ReplacesTheSet_AndSaysWhatChanged()
    {
        var client = NewClient();
        var read = new ApiScope(1, ApiScope.StockRead, "Read stock");
        var reserve = new ApiScope(2, ApiScope.StockReserve, "Reserve stock");
        var usage = new ApiScope(5, ApiScope.UsageRead, "Usage");

        Assert.Equal("+1,2 -", Changes(client.SetScopes([read, reserve], Admin, _clock)));
        Assert.Equal("+5 -2", Changes(client.SetScopes([read, usage], Admin, _clock)));
        Assert.Equal("+ -", Changes(client.SetScopes([read, usage], Admin, _clock))); // nothing changed
        Assert.Equal([1, 5], client.Scopes.Select(s => s.ApiScopeId).Order());
    }

    [Fact]
    public void ARetiredScope_CantBeGranted()
    {
        var retired = new ApiScope(9, "old.scope", "Old", isActive: false);

        Assert.Equal("scope.inactive", Assert.Throws<DomainRuleViolationException>(() => NewClient().SetScopes([retired], Admin, _clock)).Code);
    }

    [Theory]
    [InlineData("ab", "dev@partner.example", "client.name_invalid")]
    [InlineData("Partner", "not-an-email", "client.email_invalid")]
    public void BadClientDetails_AreRefused(string name, string email, string code) =>
        Assert.Equal(code,
            Assert.Throws<DomainValidationException>(() => ApiClient.Register(name, null, Guid.NewGuid(), email, Free, _clock)).Code);

    /// <summary>"+added -removed", sorted: arrays inside tuples compare by reference, text compares by value.</summary>
    private static string Changes((IReadOnlyList<int> Added, IReadOnlyList<int> Removed) changes) =>
        $"+{string.Join(',', changes.Added.Order())} -{string.Join(',', changes.Removed.Order())}";
}
