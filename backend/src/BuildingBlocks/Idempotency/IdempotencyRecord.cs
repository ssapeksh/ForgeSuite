using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.BuildingBlocks.Idempotency;

/// <summary>
/// One Idempotency-Key a caller used on one operation, and the response it got (ADR-005). Each module that needs
/// idempotent commands keeps these in its own schema (<see cref="IdempotencyModelBuilderExtensions.AddIdempotencyRecords"/>).
/// <para>
/// The row is inserted in the same transaction as the command's own changes and completed just before the commit, so
/// a committed row always has its response: there is no "in progress" state for a crash to leave behind.
/// </para>
/// </summary>
public sealed class IdempotencyRecord
{
    public const int ScopeMaxLength = 200;
    public const int KeyMaxLength = 100;
    public const int HashLength = 32; // SHA-256
    public const int LocationMaxLength = 2048;

    /// <summary>How long a key is remembered. After that, the same key runs as a new request.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromHours(24);

    private IdempotencyRecord()
    {
    }

    public long Id { get; private set; }

    /// <summary>Who used the key on what: the caller's user id plus the method and route template.</summary>
    public string Scope { get; private set; } = null!;

    public string Key { get; private set; } = null!;

    /// <summary>SHA-256 of the request as bound (path plus arguments), to spot a key reused for a different request.</summary>
    public byte[] RequestHash { get; private set; } = null!;

    // Null only inside the transaction that created the row, never once it's committed.
    public int? ResponseStatusCode { get; private set; }

    public string? ResponseBody { get; private set; }

    public string? ResponseLocation { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset ExpiresAtUtc { get; private set; }

    public static IdempotencyRecord Start(string scope, string key, byte[] requestHash, DateTimeOffset now) => new()
    {
        Scope = scope,
        Key = key,
        RequestHash = requestHash,
        CreatedAtUtc = now,
        ExpiresAtUtc = now + Retention,
    };

    public void Complete(int statusCode, string? body, string? location)
    {
        ResponseStatusCode = statusCode;
        ResponseBody = body;
        ResponseLocation = location;
    }
}

public static class IdempotencyModelBuilderExtensions
{
    /// <summary>Adds the IdempotencyRecords table to the module's (default) schema.</summary>
    public static ModelBuilder AddIdempotencyRecords(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<IdempotencyRecord>(record =>
        {
            record.ToTable("IdempotencyRecords");
            record.Property(x => x.Id).UseIdentityColumn();
            record.Property(x => x.Scope).HasMaxLength(IdempotencyRecord.ScopeMaxLength).IsUnicode(false);
            record.Property(x => x.Key).HasMaxLength(IdempotencyRecord.KeyMaxLength).IsUnicode(false);
            record.Property(x => x.RequestHash).HasMaxLength(IdempotencyRecord.HashLength).IsFixedLength();
            record.Property(x => x.ResponseLocation).HasMaxLength(IdempotencyRecord.LocationMaxLength);

            // The unique index is the whole mechanism: a second request with the same key waits on the first one's
            // uncommitted row, then fails to insert and replays what the first one stored.
            record.HasIndex(x => new { x.Scope, x.Key }).IsUnique();
            record.HasIndex(x => x.ExpiresAtUtc); // for the purge job (P2-5)
        });
        return modelBuilder;
    }
}
