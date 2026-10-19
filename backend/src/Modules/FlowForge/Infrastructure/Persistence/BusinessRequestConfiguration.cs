using ForgeSuite.Modules.FlowForge.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ForgeSuite.Modules.FlowForge.Infrastructure.Persistence;

internal sealed class BusinessRequestConfiguration : IEntityTypeConfiguration<BusinessRequest>
{
    public void Configure(EntityTypeBuilder<BusinessRequest> request)
    {
        request.ToTable("BusinessRequests");
        request.HasKey(x => x.Id);
        request.Property(x => x.Title).HasMaxLength(160).IsRequired();
        request.Property(x => x.Description).HasMaxLength(4000).IsRequired();
        request.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        request.Property(x => x.CreatedAtUtc).IsRequired();
        request.Property(x => x.UpdatedAtUtc).IsRequired();
        request.HasIndex(x => x.Status);
        request.HasIndex(x => x.CreatedAtUtc);
    }
}
