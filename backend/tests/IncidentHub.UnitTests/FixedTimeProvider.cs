namespace IncidentHub.UnitTests;

/// <summary>A clock that returns a time the test controls. Move it with <see cref="Advance"/>.</summary>
internal sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    private DateTimeOffset _utcNow = utcNow;

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan by) => _utcNow += by;
}
