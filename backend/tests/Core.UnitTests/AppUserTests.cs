using ForgeSuite.Modules.Core.Domain;

namespace Core.UnitTests;

public sealed class AppUserTests
{
    private readonly FixedTimeProvider _clock = new(new DateTimeOffset(2026, 10, 19, 9, 0, 0, TimeSpan.Zero));

    [Fact]
    public void MarkSeen_WithinTheResolution_DoesNotChangeAnything()
    {
        var user = AppUser.FirstSignIn("alice", "Alice", null, isAdmin: false, _clock);
        _clock.Advance(AppUser.LastSeenResolution - TimeSpan.FromSeconds(1));

        Assert.False(user.MarkSeen(_clock));
        Assert.Equal(user.CreatedAtUtc, user.LastSeenAtUtc);
    }

    [Fact]
    public void MarkSeen_AfterTheResolution_UpdatesLastSeen()
    {
        var user = AppUser.FirstSignIn("alice", "Alice", null, isAdmin: false, _clock);
        _clock.Advance(AppUser.LastSeenResolution);

        Assert.True(user.MarkSeen(_clock));
        Assert.Equal(_clock.GetUtcNow(), user.LastSeenAtUtc);
    }

    [Fact]
    public void PreProvisioned_HasNeverBeenSeen_UntilTheFirstLogin()
    {
        var user = AppUser.PreProvision("bob", "Bob", "bob@example.com", _clock);
        Assert.Null(user.LastSeenAtUtc);

        Assert.True(user.MarkSeen(_clock)); // first login, even at the same instant
        Assert.Equal(_clock.GetUtcNow(), user.LastSeenAtUtc);
    }

    [Fact]
    public void RelinkTo_ChangesOnlyTheSubject_SoEverythingThatPointsAtTheIdStillDoes()
    {
        var user = AppUser.FirstSignIn("alice", "Alice", "alice@example.com", isAdmin: false, _clock);
        var id = user.Id;

        user.RelinkTo("  de000000-0000-4000-8000-000000000001 ");

        Assert.Equal(("de000000-0000-4000-8000-000000000001", id, "Alice"), (user.ExternalSubjectId, user.Id, user.DisplayName));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void RelinkTo_ABlankSubject_IsRefused(string subject)
    {
        Assert.Throws<ArgumentException>(() => AppUser.FirstSignIn("alice", "Alice", null, isAdmin: false, _clock).RelinkTo(subject));
    }
}
