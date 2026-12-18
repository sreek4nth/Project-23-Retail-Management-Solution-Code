using BoutiquePOS.Domain.Entities.Purchasing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Purchasing;

public class PurchaseOrderLineItemConfiguration : IEntityTypeConfiguration<PurchaseOrderLineItem>
{
    public void Configure(EntityTypeBuilder<PurchaseOrderLineItem> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.TenantId).IsRequired();
        builder.Property(e => e.PurchaseOrderId).IsRequired();
        builder.Property(e => e.ProductVariantId).IsRequired();
        builder.Property(e => e.OrderedQuantity).IsRequired();

        builder.Property(e => e.ExpectedCostPrice)
               .IsRequired()
               .HasColumnType("numeric(18,2)");

        builder.Property(e => e.LineTotal)
               .IsRequired()
               .HasColumnType("numeric(18,2)");

        // W1 slice 6c: unit snapshot (all null when no unit was chosen).
        builder.Property(e => e.EnteredUnitCode).HasMaxLength(10);
        builder.Property(e => e.EnteredUnitFactor).HasColumnType("numeric(18,6)");
        builder.Property(e => e.EnteredQuantity).HasColumnType("numeric(18,3)");

        builder.HasIndex(e => new { e.TenantId, e.PurchaseOrderId });
        builder.HasIndex(e => new { e.TenantId, e.ProductVariantId });

        builder.HasOne(e => e.ProductVariant)
               .WithMany()
               .HasForeignKey(e => e.ProductVariantId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable("purchase_order_line_items");
    }
}
