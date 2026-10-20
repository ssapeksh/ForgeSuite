using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.Core.Domain;

namespace Core.UnitTests;

/// <summary>ADR-012: the account lifecycle, Pending → Active ⇄ Deactivated, Pending → Rejected → Active.</summary>
public sealed class UserLifecycleTests
{
    private static readonly Guid Admin = Guid.NewGuid();

    private readonly FixedTimeProvider _clock = new(new DateTimeOffset(2026, 10, 20, 9, 0, 0, TimeSpan.Zero));

    [Fact]
    public void FirstSignIn_StartsPending_UnlessTheTokenSaysAdmin()
    {
        Assert.Equal(UserStatus.Pending, AppUser.FirstSignIn("new", "New", null, isAdmin: false, _clock).Status);
        Assert.Equal(UserStatus.Active, AppUser.FirstSignIn("boss", "Boss", null, isAdmin: true, _clock).Status);
    }

    [Fact]
    public void PreProvisioned_StartsActive_BecauseAnAdminCreatedIt()
    {
        var user = AppUser.PreProvision("bob", "Bob", null, _clock);

        Assert.Equal((UserStatus.Active, true, (Guid?)null, 0), (user.Status, user.IsActive, user.StatusChangedBy, user.StatusVersion));
    }

    [Fact]
    public void Approve_Pending_BecomesActive_AndRecordsWhoAndWhen()
    {
        var user = Pending();
        _clock.Advance(TimeSpan.FromHours(2));

        user.Approve(Admin, _clock);

        Assert.Equal((UserStatus.Active, Admin, _clock.GetUtcNow(), (string?)null, 1),
            (user.Status, user.StatusChangedBy, user.StatusChangedAtUtc, user.StatusReason, user.StatusVersion));
    }

    [Fact]
    public void Reject_KeepsTheTrimmedReason_AndCanStillBeApprovedLater()
    {
        var user = Pending();

        user.Reject(Admin, "  Not an employee  ", _clock);
        Assert.Equal((UserStatus.Rejected, "Not an employee"), (user.Status, user.StatusReason));

        user.Approve(Admin, _clock); // the admin changed their mind
        Assert.Equal((UserStatus.Active, (string?)null, 2), (user.Status, user.StatusReason, user.StatusVersion));
    }

    [Fact]
    public void Deactivate_ThenReactivate_RoundTrips()
    {
        var user = AppUser.PreProvision("carol", "Carol", null, _clock);

        user.Deactivate(Admin, "Left the company", _clock);
        Assert.Equal((UserStatus.Deactivated, "Left the company", false), (user.Status, user.StatusReason, user.IsActive));

        user.Reactivate(Admin, _clock);
        Assert.Equal((UserStatus.Active, (string?)null, 2), (user.Status, user.StatusReason, user.StatusVersion));
    }

    public static TheoryData<string, UserStatus> InvalidTransitions => new()
    {
        { "reject", UserStatus.Active },
        { "deactivate", UserStatus.Pending },
        { "deactivate", UserStatus.Rejected },
        { "reactivate", UserStatus.Pending },
        { "reactivate", UserStatus.Active },
        { "approve", UserStatus.Active },
        { "approve", UserStatus.Deactivated }, // reactivate is the verb for that
    };

    [Theory]
    [MemberData(nameof(InvalidTransitions))]
    public void Transition_NotAllowedFromTheCurrentStatus_IsRefused_AndChangesNothing(string action, UserStatus from)
    {
        var user = In(from);
        var version = user.StatusVersion;

        var error = Assert.Throws<DomainRuleViolationException>(() => Act(user, action, Admin));

        Assert.Equal("user.invalid_transition", error.Code);
        Assert.Equal((from, version), (user.Status, user.StatusVersion));
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("reject")]
    [InlineData("deactivate")]
    [InlineData("reactivate")]
    public void Transition_OnYourOwnAccount_IsForbidden(string action)
    {
        var user = AppUser.PreProvision("admin", "Admin", null, _clock);

        var error = Assert.Throws<DomainForbiddenException>(() => Act(user, action, user.Id));

        Assert.Equal("user.self_action", error.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void RejectOrDeactivate_WithoutAReason_IsRefused(string? reason)
    {
        Assert.Equal("user.reason_required",
            Assert.Throws<DomainValidationException>(() => Pending().Reject(Admin, reason, _clock)).Code);
        Assert.Equal("user.reason_required",
            Assert.Throws<DomainValidationException>(() => AppUser.PreProvision("x", "X", null, _clock).Deactivate(Admin, reason, _clock)).Code);
    }

    private AppUser Pending() => AppUser.FirstSignIn("new", "New", null, isAdmin: false, _clock);

    private AppUser In(UserStatus status)
    {
        var user = Pending();
        switch (status)
        {
            case UserStatus.Active:
                user.Approve(Admin, _clock);
                break;
            case UserStatus.Rejected:
                user.Reject(Admin, "No", _clock);
                break;
            case UserStatus.Deactivated:
                user.Approve(Admin, _clock);
                user.Deactivate(Admin, "Left", _clock);
                break;
        }

        return user;
    }

    private void Act(AppUser user, string action, Guid by)
    {
        switch (action)
        {
            case "approve": user.Approve(by, _clock); break;
            case "reject": user.Reject(by, "Because", _clock); break;
            case "deactivate": user.Deactivate(by, "Because", _clock); break;
            case "reactivate": user.Reactivate(by, _clock); break;
            default: throw new ArgumentOutOfRangeException(nameof(action));
        }
    }
}
