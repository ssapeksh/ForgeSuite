using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ForgeSuite.BuildingBlocks.Persistence;

/// <summary>
/// Optimistic concurrency with a SQL Server rowversion kept as an EF shadow property (ADR-004), so domain
/// classes don't carry a persistence detail. EF adds "WHERE RowVersion = @original" to every UPDATE/DELETE of
/// the row; a stale write then affects no rows and SaveChanges throws DbUpdateConcurrencyException (→ 409).
/// </summary>
public static class RowVersionExtensions
{
    public const string PropertyName = "RowVersion";

    public static EntityTypeBuilder<T> HasRowVersion<T>(this EntityTypeBuilder<T> entity) where T : class
    {
        entity.Property<byte[]>(PropertyName).IsRowVersion().IsRequired(); // SQL Server always fills it
        return entity;
    }

    /// <summary>The entity tag of a tracked entity, as last read from the database.</summary>
    public static string EntityTagOf(this DbContext db, object entity) =>
        EntityTag.Format((byte[])db.Entry(entity).Property(PropertyName).OriginalValue!);

    /// <summary>Throws 412 concurrency.stale when the caller's If-Match doesn't match the tracked entity's version.</summary>
    public static void EnsureMatches(this DbContext db, object entity, IfMatch? ifMatch, string what)
    {
        if (ifMatch is not null && !ifMatch.Matches(db.EntityTagOf(entity)))
            throw new DomainPreconditionFailedException("concurrency.stale",
                $"The {what} has changed since you read it. Reload it (GET returns the current ETag) and try again.");
    }
}
