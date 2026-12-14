using BoutiquePOS.Domain.Entities.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Inventory;

public class LowStockConfigurationConfiguration : IEntityTypeConfiguration<LowStockConfiguration>
{
    public void Configure(EntityTypeBuilder<LowStockConfiguration> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.TenantId).IsRequired();
        builder.Property(e => e.ProductVariantId).IsRequired();
        builder.Property(e => e.ThresholdQuantity).IsRequired();

        // One threshold per variant per tenant
        builder.HasIndex(e => new { e.TenantId, e.ProductVariantId }).IsUnique();

        builder.HasOne(e => e.ProductVariant)
               .WithOne(v => v.LowStockConfiguration)
               .HasForeignKey<LowStockConfiguration>(e => e.ProductVariantId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable("low_stock_configurations");
    }
}
