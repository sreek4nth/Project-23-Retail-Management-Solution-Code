using BoutiquePOS.Domain.Entities.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Inventory;

public class StockAdjustmentConfiguration : IEntityTypeConfiguration<StockAdjustment>
{
    public void Configure(EntityTypeBuilder<StockAdjustment> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.TenantId).IsRequired();
        builder.Property(e => e.ProductVariantId).IsRequired();
        builder.Property(e => e.AdjustmentType).IsRequired()
               .HasConversion<string>()
               .HasMaxLength(50);
        builder.Property(e => e.QuantityChange).IsRequired();
        builder.Property(e => e.Reason).IsRequired().HasMaxLength(500);
        builder.Property(e => e.AdjustedByUserId).IsRequired();
        builder.Property(e => e.AdjustedAt).IsRequired();

        builder.HasIndex(e => new { e.TenantId, e.ProductVariantId });
        builder.HasIndex(e => e.TenantId);

        builder.HasOne(e => e.ProductVariant)
               .WithMany(v => v.StockAdjustments)
               .HasForeignKey(e => e.ProductVariantId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable("stock_adjustments");
    }
}
