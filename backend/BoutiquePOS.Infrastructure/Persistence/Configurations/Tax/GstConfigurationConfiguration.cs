using BoutiquePOS.Domain.Entities.Tax;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Tax;

public class GstConfigurationConfiguration : IEntityTypeConfiguration<GstConfiguration>
{
    public void Configure(EntityTypeBuilder<GstConfiguration> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.GstRegistrationNumber).IsRequired().HasMaxLength(20);
        builder.Property(e => e.LegalBusinessName).IsRequired().HasMaxLength(200);
        builder.Property(e => e.DefaultGstType).HasConversion<int>();
        builder.HasIndex(e => new { e.TenantId, e.IsActive })
               .HasFilter("\"IsActive\" = true").IsUnique();
        builder.ToTable("gst_configurations");
    }
}