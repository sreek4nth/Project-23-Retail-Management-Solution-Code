using BoutiquePOS.Domain.Entities.Purchasing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Purchasing;

public class SupplierPaymentConfiguration : IEntityTypeConfiguration<SupplierPayment>
{
    public void Configure(EntityTypeBuilder<SupplierPayment> builder)
    {
        builder.ToTable("supplier_payments");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Amount).HasPrecision(18, 2);
        builder.Property(x => x.PaymentMode).HasConversion<string>().HasMaxLength(50).IsRequired();
        builder.Property(x => x.Reference).HasMaxLength(200);
        builder.Property(x => x.Remarks).HasMaxLength(1000);
        builder.Property(x => x.ReversalReason).HasMaxLength(500);   // W4 slice 3
        builder.HasOne(x => x.Supplier).WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.TenantId, x.SupplierId, x.PaymentDate });
        builder.HasIndex(x => new { x.TenantId, x.LegalEntityId });   // W4 slice 1

        // C4 P0-6: shift attribution.
        builder.HasIndex(x => new { x.TenantId, x.ShiftId });
        builder.HasOne<BoutiquePOS.Domain.Entities.Shifts.Shift>()
            .WithMany()
            .HasForeignKey(x => x.ShiftId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_supplier_payments_shift");
    }
}

// W4 slice 3: which bill a supplier payment pays.
public class SupplierPaymentAllocationConfiguration : IEntityTypeConfiguration<SupplierPaymentAllocation>
{
    public void Configure(EntityTypeBuilder<SupplierPaymentAllocation> builder)
    {
        builder.ToTable("supplier_payment_allocations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Amount).HasPrecision(18, 2);
        builder.HasOne<SupplierPayment>().WithMany().HasForeignKey(x => x.SupplierPaymentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupplierBill>().WithMany().HasForeignKey(x => x.SupplierBillId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.TenantId, x.SupplierPaymentId });
        builder.HasIndex(x => new { x.TenantId, x.SupplierBillId });
    }
}
