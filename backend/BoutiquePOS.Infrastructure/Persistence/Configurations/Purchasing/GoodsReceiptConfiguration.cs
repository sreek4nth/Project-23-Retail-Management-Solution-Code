using BoutiquePOS.Domain.Entities.Purchasing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Purchasing;

public class GoodsReceiptConfiguration : IEntityTypeConfiguration<GoodsReceipt>
{
    public void Configure(EntityTypeBuilder<GoodsReceipt> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.TenantId).IsRequired();
        builder.Property(e => e.PurchaseOrderId).IsRequired();

        builder.Property(e => e.ReceiptNumber)
               .IsRequired()
               .HasMaxLength(50);

        builder.HasIndex(e => new { e.TenantId, e.ReceiptNumber })
               .IsUnique();

        builder.Property(e => e.ReceivedDate).IsRequired();
        builder.Property(e => e.ReceivedByUserId).IsRequired();
        builder.Property(e => e.Remarks).HasMaxLength(500);

        builder.HasIndex(e => new { e.TenantId, e.PurchaseOrderId });

        // W3 slice 1: receiving place (shop or godown).
        builder.Property(e => e.ReceivingLocationKind).HasConversion<string>().HasMaxLength(10);

        builder.HasMany(e => e.LineItems)
               .WithOne(li => li.GoodsReceipt)
               .HasForeignKey(li => li.GoodsReceiptId)
               .OnDelete(DeleteBehavior.Cascade);

        builder.ToTable("goods_receipts");
    }
}
