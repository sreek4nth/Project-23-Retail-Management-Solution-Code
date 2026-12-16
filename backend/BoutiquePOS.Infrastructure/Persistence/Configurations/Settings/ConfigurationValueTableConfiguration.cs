using BoutiquePOS.Domain.Entities.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Settings;

// W1 NR-22: one current value per (tenant, key, level, scope). Older versions stay for history.
public class ConfigurationValueTableConfiguration : IEntityTypeConfiguration<ConfigurationValue>
{
    public void Configure(EntityTypeBuilder<ConfigurationValue> builder)
    {
        builder.ToTable("configuration_values");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TenantId).IsRequired();
        builder.Property(x => x.Key).IsRequired().HasMaxLength(100);
        builder.Property(x => x.Level).HasConversion<int>().IsRequired();
        builder.Property(x => x.Value).HasMaxLength(2000);

        builder.HasIndex(x => new { x.TenantId, x.Key, x.Level, x.ScopeId })
            .IsUnique()
            .HasFilter("\"IsCurrent\"")
            .HasDatabaseName("uq_configuration_values_current");

        builder.HasIndex(x => new { x.TenantId, x.Key, x.Level, x.ScopeId, x.Version })
            .IsUnique()
            .HasDatabaseName("uq_configuration_values_version");
    }
}