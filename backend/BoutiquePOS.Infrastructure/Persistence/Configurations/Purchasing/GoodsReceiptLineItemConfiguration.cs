using BoutiquePOS.Domain.Entities.Purchasing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Purchasing;

public class GoodsReceiptLineItemConfiguration : IEntityTypeConfiguration<GoodsReceiptLineItem>
{
    public void Configure(EntityTypeBuilder<GoodsReceiptLineItem> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.TenantId).IsRequired();
        builder.Property(e => e.GoodsReceiptId).IsRequired();
        builder.Property(e => e.PurchaseOrderLineItemId).IsRequired();
        builder.Property(e => e.ReceivedQuantity).IsRequired();

        builder.Property(e => e.ActualCostPrice)
               .IsRequired()
               .HasColumnType("numeric(18,2)");

        builder.Property(e => e.QualityRemarks).HasMaxLength(500);

        builder.HasIndex(e => new { e.TenantId, e.GoodsReceiptId });
        builder.HasIndex(e => new { e.TenantId, e.PurchaseOrderLineItemId });

        builder.HasOne(e => e.PurchaseOrderLineItem)
               .WithMany(li => li.GoodsReceiptLineItems)
               .HasForeignKey(e => e.PurchaseOrderLineItemId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable("goods_receipt_line_items");
    }
}
