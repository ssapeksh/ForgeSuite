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

        // The unique index is also what makes just-in-time provisioning safe under concurrency.
        user.HasIndex(x => x.ExternalSubjectId).IsUnique();
        user.HasIndex(x => x.Email).IsUnique().HasFilter("[Email] IS NOT NULL");
    }
}
