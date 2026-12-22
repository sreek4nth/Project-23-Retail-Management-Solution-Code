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
