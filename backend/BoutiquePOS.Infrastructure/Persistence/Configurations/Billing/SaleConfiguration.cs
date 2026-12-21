using BoutiquePOS.Domain.Entities.Billing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Billing;

public class SaleConfiguration : IEntityTypeConfiguration<Sale>
{
    public void Configure(EntityTypeBuilder<Sale> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.CustomerReference).HasMaxLength(200);
        builder.Property(e => e.SubTotal).HasColumnType("numeric(18,2)");
        builder.Property(e => e.ItemDiscountTotal).HasColumnType("numeric(18,2)");
        builder.Property(e => e.InvoiceDiscountValue).HasColumnType("numeric(18,2)");
        builder.Property(e => e.InvoiceDiscountAmount).HasColumnType("numeric(18,2)");
        builder.Property(e => e.TaxableTotal).HasColumnType("numeric(18,2)");
        builder.Property(e => e.GstTotal).HasColumnType("numeric(18,2)");
        builder.Property(e => e.GrandTotal).HasColumnType("numeric(18,2)");

        // Phase 4 ? optional Customer FK (nullable, no cascade delete)
        builder.HasOne(e => e.Customer)
               .WithMany(c => c.Sales)
               .HasForeignKey(e => e.CustomerId)
               .IsRequired(false)
               .OnDelete(DeleteBehavior.SetNull);

        builder.HasMany(e => e.Items)
               .WithOne(i => i.Sale)
               .HasForeignKey(i => i.SaleId)
               .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(e => new { e.TenantId, e.CreatedAt });
        builder.HasIndex(e => new { e.TenantId, e.CustomerId });

        // C4 P0-6: shift attribution.
        builder.HasIndex(e => new { e.TenantId, e.ShiftId });
        builder.HasOne<BoutiquePOS.Domain.Entities.Shifts.Shift>()
            .WithMany()
            .HasForeignKey(e => e.ShiftId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_sales_shift");

        // W2 slice 2a (GAP-W1-021): shop and counter of the posting shift.
        builder.HasOne<BoutiquePOS.Domain.Entities.Organization.Shop>()
            .WithMany()
            .HasForeignKey(e => e.ShopId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_sales_shop");
        builder.HasOne<BoutiquePOS.Domain.Entities.Organization.Counter>()
            .WithMany()
            .HasForeignKey(e => e.CounterId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_sales_counter");
        builder.HasIndex(e => new { e.TenantId, e.ShopId, e.CreatedAt })
            .HasDatabaseName("ix_sales_tenant_shop_created");
        builder.HasIndex(e => e.CounterId)
            .HasDatabaseName("ix_sales_counter");

        // C4 Phase D: CreditApprovalId is an FK to approval_tokens (Purpose = CreditLimitException).
        // Explicit config because Sale has two FKs to ApprovalToken (ManagerApprovalId and
        // CreditApprovalId); convention-inference for both would leave the relationship
        // invisible in this file. See C4 ADR 004 D4, D11.
        builder.HasOne<BoutiquePOS.Domain.Entities.Billing.ApprovalToken>()
               .WithMany()
               .HasForeignKey(e => e.CreditApprovalId)
               .IsRequired(false)
               .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable("sales");
    }
}
