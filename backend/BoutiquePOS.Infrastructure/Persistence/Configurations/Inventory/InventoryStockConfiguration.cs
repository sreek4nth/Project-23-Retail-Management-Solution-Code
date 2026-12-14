using BoutiquePOS.Domain.Entities.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Inventory;

public class InventoryStockConfiguration : IEntityTypeConfiguration<InventoryStock>
{
    public void Configure(EntityTypeBuilder<InventoryStock> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.TenantId).IsRequired();
        builder.Property(e => e.ProductVariantId).IsRequired();
        builder.Property(e => e.QuantityOnHand).IsRequired().HasPrecision(18, 3);
        builder.Property(e => e.AverageCost).HasPrecision(18, 4);
        builder.Property(e => e.TotalCostValue).HasPrecision(18, 2);
        builder.Property(e => e.LastUpdatedAt).IsRequired();

        // One stock row per variant per tenant - enforced at DB level
        builder.HasIndex(e => new { e.TenantId, e.ProductVariantId }).IsUnique();

        builder.HasOne(e => e.ProductVariant)
               .WithOne(v => v.InventoryStock)
               .HasForeignKey<InventoryStock>(e => e.ProductVariantId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable("inventory_stocks");
    }
}
