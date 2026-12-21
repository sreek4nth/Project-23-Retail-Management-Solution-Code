using BoutiquePOS.Domain.Entities.Purchasing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Purchasing;

public class SupplierBillConfiguration : IEntityTypeConfiguration<SupplierBill>
{
    public void Configure(EntityTypeBuilder<SupplierBill> builder)
    {
        builder.ToTable("supplier_bills");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.BillNumber).IsRequired().HasMaxLength(100);
        builder.Property(x => x.State).HasConversion<string>().HasMaxLength(50).IsRequired();
        builder.Property(x => x.SubTotal).HasPrecision(18, 2);
        builder.Property(x => x.TaxTotal).HasPrecision(18, 2);
        builder.Property(x => x.GrandTotal).HasPrecision(18, 2);
        builder.Property(x => x.Remarks).HasMaxLength(1000);
        builder.Property(x => x.VoidReason).HasMaxLength(500);
        // W3 slice 3: cost parts and allocation.
        builder.Property(x => x.BillDiscountAmount).HasPrecision(18, 2).HasDefaultValue(0m);
        builder.Property(x => x.FreightAmount).HasPrecision(18, 2).HasDefaultValue(0m);
        builder.Property(x => x.OtherChargesAmount).HasPrecision(18, 2).HasDefaultValue(0m);
        builder.Property(x => x.RoundingAmount).HasPrecision(18, 2).HasDefaultValue(0m);
        builder.Property(x => x.CostingPolicy).HasMaxLength(300);
        builder.Property(x => x.CostingStatus).HasMaxLength(300);
        builder.Property(x => x.AllocationRemainder).HasPrecision(18, 2);
        // W3 slice 4: frozen terms.
        builder.Property(x => x.TermsCashDiscountPercent).HasPrecision(5, 2);
        builder.HasOne(x => x.Supplier).WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.Lines).WithOne(x => x.SupplierBill).HasForeignKey(x => x.SupplierBillId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.TenantId, x.SupplierId, x.BillNumber }).IsUnique().HasFilter("\"State\" <> 'Voided'");
    }
}
