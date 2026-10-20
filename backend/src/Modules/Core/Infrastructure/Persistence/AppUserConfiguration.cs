using ForgeSuite.Modules.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ForgeSuite.Modules.Core.Infrastructure.Persistence;

internal sealed class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    public void Configure(EntityTypeBuilder<AppUser> user)
    {
        user.ToTable("AppUsers");
        user.HasKey(x => x.Id);
        user.Property(x => x.ExternalSubjectId).HasMaxLength(200).IsRequired();
        user.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
        user.Property(x => x.Email).HasMaxLength(320);
        user.Property(x => x.CreatedAtUtc).IsRequired();

        user.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        user.Property(x => x.StatusReason).HasMaxLength(AppUser.ReasonMaxLength);
        user.Ignore(x => x.IsActive);

        // ADR-012: only status changes move the version, so EF adds "WHERE StatusVersion = @original" to every
        // UPDATE of the row. Last-seen writes go around the change tracker (CurrentUser) and never collide.
        user.Property(x => x.StatusVersion).IsConcurrencyToken();

        // The unique index is also what makes just-in-time provisioning safe under concurrency.
        user.HasIndex(x => x.ExternalSubjectId).IsUnique();
        user.HasIndex(x => x.Email).IsUnique().HasFilter("[Email] IS NOT NULL");
        user.HasIndex(x => x.Status);
    }
}
