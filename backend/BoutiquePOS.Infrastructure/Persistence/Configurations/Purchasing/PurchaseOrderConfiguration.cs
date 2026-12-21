using BoutiquePOS.Domain.Entities.Purchasing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Purchasing;

public class PurchaseOrderConfiguration : IEntityTypeConfiguration<PurchaseOrder>
{
    public void Configure(EntityTypeBuilder<PurchaseOrder> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.TenantId).IsRequired();

        builder.Property(e => e.PoNumber)
               .IsRequired()
               .HasMaxLength(50);

        builder.HasIndex(e => new { e.TenantId, e.PoNumber })
               .IsUnique();

        // W3 slice 2: direct purchase marker.
        builder.Property(e => e.IsDirectPurchase).HasDefaultValue(false);

        builder.Property(e => e.SupplierId).IsRequired();

        builder.Property(e => e.Status)
               .IsRequired()
               .HasConversion<string>()
               .HasMaxLength(20);

        builder.Property(e => e.OrderDate).IsRequired();

        builder.Property(e => e.Remarks).HasMaxLength(1000);

        builder.Property(e => e.TotalExpectedCost)
               .IsRequired()
               .HasColumnType("numeric(18,2)");

        builder.Property(e => e.CreatedByUserId).IsRequired();
        builder.Property(e => e.CancellationReason).HasMaxLength(500);

        builder.HasIndex(e => new { e.TenantId, e.SupplierId });
        builder.HasIndex(e => new { e.TenantId, e.Status });

        builder.HasOne(e => e.Supplier)
               .WithMany()
               .HasForeignKey(e => e.SupplierId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(e => e.LineItems)
               .WithOne(li => li.PurchaseOrder)
               .HasForeignKey(li => li.PurchaseOrderId)
               .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(e => e.GoodsReceipts)
               .WithOne(gr => gr.PurchaseOrder)
               .HasForeignKey(gr => gr.PurchaseOrderId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable("purchase_orders");
    }
}
