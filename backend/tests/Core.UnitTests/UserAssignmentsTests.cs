using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.Core.Domain;

namespace Core.UnitTests;

public sealed class UserAssignmentsTests
{
    private static readonly Guid Alice = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    private readonly FixedTimeProvider _clock = new(new DateTimeOffset(2026, 10, 19, 9, 0, 0, TimeSpan.Zero));
    private readonly Department _it = new Department("IT", "IT", null).WithId(1);
    private readonly Position _engineer;
    private readonly Position _onCall;
    private readonly Position _mentor;

    public UserAssignmentsTests()
    {
        _engineer = new Position(_it, "Engineer", 10, null).WithId(1);
        _onCall = new Position(_it, "On-call Lead", 15, null).WithId(2);
        _mentor = new Position(_it, "Mentor", 12, null).WithId(3);
    }

    /// <summary>Alice holds the given positions, the first one as primary.</summary>
    private UserAssignments AliceHolding(params Position[] positions)
    {
        var active = new List<PositionAssignment>();
        foreach (var position in positions)
        {
            var (added, _) = new UserAssignments(Alice, active).Assign(position, makePrimary: false, _clock);
            active.Add(added);
        }

        return new UserAssignments(Alice, active);
    }

    [Fact]
    public void Assign_TheFirstAssignmentIsAlwaysPrimary()
    {
        var (added, demoted) = AliceHolding().Assign(_engineer, makePrimary: false, _clock);

        Assert.True(added.IsPrimary);
        Assert.Null(demoted);
        Assert.Equal(_clock.GetUtcNow(), added.StartsOnUtc);
    }

    [Fact]
    public void Assign_ASecondPosition_IsNotPrimaryByDefault()
    {
        var alice = AliceHolding(_engineer);

        var (added, demoted) = alice.Assign(_onCall, makePrimary: false, _clock);

        Assert.False(added.IsPrimary);
        Assert.Null(demoted);
        Assert.True(alice.Primary!.PositionId == _engineer.Id);
    }

    [Fact]
    public void Assign_WithMakePrimary_DemotesThePreviousPrimary()
    {
        var alice = AliceHolding(_engineer);
        var previous = alice.Primary!;

        var (added, demoted) = alice.Assign(_onCall, makePrimary: true, _clock);

        Assert.True(added.IsPrimary);
        Assert.Same(previous, demoted);
        Assert.False(previous.IsPrimary);
    }

    [Fact]
    public void Assign_ThePositionAlreadyHeld_IsADuplicate()
    {
        var error = Assert.Throws<DomainRuleViolationException>(() => AliceHolding(_engineer).Assign(_engineer, false, _clock));
        Assert.Equal("assignment.duplicate", error.Code);
    }

    [Fact]
    public void Assign_AnInactivePosition_IsRejected()
    {
        _mentor.Deactivate(hasActiveHolders: false, hasActiveReports: false);

        var error = Assert.Throws<DomainRuleViolationException>(() => AliceHolding().Assign(_mentor, false, _clock));
        Assert.Equal("assignment.position_inactive", error.Code);
    }

    [Fact]
    public void End_ThePrimaryWhileOthersRemain_RequiresANewPrimary()
    {
        var alice = AliceHolding(_engineer, _onCall);

        var error = Assert.Throws<DomainRuleViolationException>(() => alice.End(_engineer.Id, newPrimaryPositionId: null, _clock));
        Assert.Equal("assignment.primary_required", error.Code);
        Assert.True(alice.Primary!.IsActive);
    }

    [Fact]
    public void End_ThePrimaryWithANewPrimary_PromotesIt()
    {
        var alice = AliceHolding(_engineer, _onCall, _mentor);
        _clock.Advance(TimeSpan.FromDays(30));

        var (ended, promoted) = alice.End(_engineer.Id, newPrimaryPositionId: _mentor.Id, _clock);

        Assert.False(ended.IsActive);
        Assert.False(ended.IsPrimary);
        Assert.Equal(_clock.GetUtcNow(), ended.EndsOnUtc);
        Assert.Equal(_mentor.Id, promoted!.PositionId);
        Assert.True(promoted.IsPrimary);
    }

    [Fact]
    public void End_ANewPrimaryThatIsNotOneOfTheirs_IsRejected()
    {
        var alice = AliceHolding(_engineer, _onCall);

        var error = Assert.Throws<DomainRuleViolationException>(() => alice.End(_engineer.Id, newPrimaryPositionId: 999, _clock));
        Assert.Equal("assignment.primary_invalid", error.Code);
    }

    [Fact]
    public void End_TheOnlyAssignment_LeavesNoPrimary()
    {
        var alice = AliceHolding(_engineer);

        var (ended, promoted) = alice.End(_engineer.Id, newPrimaryPositionId: null, _clock);

        Assert.False(ended.IsActive);
        Assert.Null(promoted);
    }

    [Fact]
    public void End_ANonPrimary_NeedsNoNewPrimary()
    {
        var alice = AliceHolding(_engineer, _onCall);

        var (ended, promoted) = alice.End(_onCall.Id, newPrimaryPositionId: null, _clock);

        Assert.False(ended.IsActive);
        Assert.Null(promoted);
        Assert.True(alice.Active.Single(a => a.PositionId == _engineer.Id).IsPrimary);
    }

    [Fact]
    public void MakePrimary_SwapsTheFlag()
    {
        var alice = AliceHolding(_engineer, _onCall);

        var demoted = alice.MakePrimary(_onCall.Id);

        Assert.Equal(_engineer.Id, demoted!.PositionId);
        Assert.Single(alice.Active, a => a.IsPrimary);
        Assert.Equal(_onCall.Id, alice.Primary!.PositionId);
    }

    [Fact]
    public void MakePrimary_OfAPositionNotHeld_IsNotFound()
    {
        var error = Assert.Throws<DomainNotFoundException>(() => AliceHolding(_engineer).MakePrimary(_mentor.Id));
        Assert.Equal("assignment.not_found", error.Code);
    }
}
