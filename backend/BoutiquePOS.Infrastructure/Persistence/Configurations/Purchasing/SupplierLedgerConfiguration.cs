using BoutiquePOS.Domain.Entities.Purchasing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Purchasing;

public class SupplierLedgerConfiguration : IEntityTypeConfiguration<SupplierLedger>
{
    public void Configure(EntityTypeBuilder<SupplierLedger> builder)
    {
        builder.ToTable("supplier_ledgers");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.MovementType).HasConversion<string>().HasMaxLength(50).IsRequired();
        builder.Property(x => x.AmountDelta).HasPrecision(18, 2);
        builder.Property(x => x.BalanceAfter).HasPrecision(18, 2);
        builder.Property(x => x.Reason).IsRequired().HasMaxLength(500);
        builder.HasOne(x => x.Supplier).WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.TenantId, x.SupplierId, x.OccurredAt });
        builder.HasIndex(x => new { x.TenantId, x.LegalEntityId, x.SupplierId });   // W4 slice 1: per-entity books
    }
}

// W3 slice 4: later cash discounts on posted bills; one posted (not reversed) per bill.
public class SupplierCashDiscountConfiguration : IEntityTypeConfiguration<SupplierCashDiscount>
{
    public void Configure(EntityTypeBuilder<SupplierCashDiscount> builder)
    {
        builder.ToTable("supplier_cash_discounts");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Amount).HasPrecision(18, 2);
        builder.Property(x => x.Reference).HasMaxLength(100);
        builder.Property(x => x.ReversalReason).HasMaxLength(300);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.HasIndex(x => new { x.TenantId, x.SupplierBillId }).IsUnique().HasFilter("\"Status\" = 'Posted'");
        builder.HasIndex(x => new { x.TenantId, x.SupplierId });
    }
}
