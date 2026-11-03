using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.BuildingBlocks.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.BuildingBlocks.Persistence;

/// <summary>
/// Stamps <see cref="IAuditable.CreatedBy"/> and <see cref="IAuditable.UpdatedBy"/> with the signed-in user just before
/// every save, or <see cref="AuditActor.System"/> when nobody is signed in (seeders, background jobs).
/// </summary>
/// <remarks>
/// Takes the request's service provider rather than <see cref="ICurrentUser"/> itself: Core's ICurrentUser needs
/// CoreDbContext, whose options create this interceptor, so asking for it up front would be a dependency cycle. It's
/// resolved only when an audited entity is actually being saved.
/// </remarks>
internal sealed class AuditingInterceptor(IServiceProvider services) : SaveChangesInterceptor
{
    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } db && Changed(db) is { Count: > 0 } entries)
        {
            var actor = await ActorAsync(cancellationToken);
            foreach (var entry in entries)
            {
                if (entry.State == EntityState.Added)
                    entry.Property(nameof(IAuditable.CreatedBy)).CurrentValue = actor;
                entry.Property(nameof(IAuditable.UpdatedBy)).CurrentValue = actor;
            }
        }

        return result;
    }

    /// <summary>Finding the user may need the database (first sign-in), so audited entities are saved asynchronously.</summary>
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result) =>
        eventData.Context is { } db && Changed(db).Count > 0
            ? throw new InvalidOperationException("Save audited entities with SaveChangesAsync.")
            : result;

    private static List<EntityEntry<IAuditable>> Changed(DbContext db) =>
        db.ChangeTracker.Entries<IAuditable>().Where(e => e.State is EntityState.Added or EntityState.Modified).ToList();

    private async Task<Guid> ActorAsync(CancellationToken cancellationToken) =>
        services.GetService<ICurrentUser>() is { IsAuthenticated: true } user
            ? await user.GetUserIdAsync(cancellationToken)
            : AuditActor.System;
}
