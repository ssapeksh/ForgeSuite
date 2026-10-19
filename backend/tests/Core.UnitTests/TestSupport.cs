namespace Core.UnitTests;

/// <summary>A clock that returns a time the test controls. Move it with <see cref="Advance"/>.</summary>
internal sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    private DateTimeOffset _utcNow = utcNow;

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan by) => _utcNow += by;
}

internal static class TestIds
{
    /// <summary>
    /// Entities get their IDs from the database. Unit tests have no database, so this sets the private
    /// Id setter by reflection, keeping test-only code out of the domain.
    /// </summary>
    public static T WithId<T>(this T entity, int id) where T : class
    {
        typeof(T).GetProperty("Id")!.SetValue(entity, id);
        return entity;
    }
}
