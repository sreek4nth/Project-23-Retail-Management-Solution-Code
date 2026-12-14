using BoutiquePOS.Domain.Entities.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Inventory;

public class StockCostLayerConfiguration : IEntityTypeConfiguration<StockCostLayer>
{
    public void Configure(EntityTypeBuilder<StockCostLayer> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.TenantId).IsRequired();
        builder.Property(e => e.ProductVariantId).IsRequired();
        builder.Property(e => e.RemainingQuantity).IsRequired().HasPrecision(18, 3);
        builder.Property(e => e.UnitCost).IsRequired().HasPrecision(18, 4);
        builder.Property(e => e.ReceivedAt).IsRequired();
        builder.Property(e => e.ReferenceType).IsRequired()
               .HasConversion<string>()
               .HasMaxLength(50);
        builder.Property(e => e.ReferenceId).IsRequired();
        builder.Property(e => e.IsEstimated).IsRequired();
        builder.Property(e => e.EstimatedReason).HasMaxLength(500);

        // Valuation queries: all layers for a variant at a point in time
        builder.HasIndex(e => new { e.TenantId, e.ProductVariantId, e.ReceivedAt });
        // Backfill lookup: all estimated opening balances
        builder.HasIndex(e => new { e.TenantId, e.IsEstimated });

        builder.HasOne(e => e.ProductVariant)
               .WithMany()
               .HasForeignKey(e => e.ProductVariantId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable("stock_cost_layers");
    }
}
