using BoutiquePOS.Domain.Entities.Returns;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Returns;

public class SaleReturnConfiguration : IEntityTypeConfiguration<SaleReturn>
{
    public void Configure(EntityTypeBuilder<SaleReturn> entity)
    {
        entity.HasKey(e => e.Id);

        entity.Property(e => e.ReturnReason).IsRequired().HasMaxLength(500);
        entity.Property(e => e.Notes).HasMaxLength(1000);
        entity.Property(e => e.TotalRefundableAmount).HasColumnType("numeric(18,2)");
        entity.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);

        // Tenant-scoped index for history queries
        entity.HasIndex(e => new { e.TenantId, e.ReturnDate });
        entity.HasIndex(e => new { e.TenantId, e.OriginalSaleId });

        entity.HasOne(e => e.OriginalSale)
              .WithMany()
              .HasForeignKey(e => e.OriginalSaleId)
              .OnDelete(DeleteBehavior.Restrict);

        entity.HasMany(e => e.Items)
              .WithOne(i => i.SaleReturn)
              .HasForeignKey(i => i.SaleReturnId)
              .OnDelete(DeleteBehavior.Cascade);

        // C4 P0-3: one return -> many refunds (one per settled reservation).
        entity.HasMany(e => e.RefundTransactions)
              .WithOne(r => r.SaleReturn)
              .HasForeignKey(r => r.SaleReturnId)
              .OnDelete(DeleteBehavior.Cascade);

        // C4 P0-5: approval that authorised a cashier return above the limit.
        entity.HasOne<BoutiquePOS.Domain.Entities.Billing.ApprovalToken>()
              .WithMany()
              .HasForeignKey(e => e.ReturnApprovalTokenId)
              .IsRequired(false)
              .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne(e => e.ExchangeTransaction)
              .WithOne(x => x.SaleReturn)
              .HasForeignKey<ExchangeTransaction>(x => x.SaleReturnId)
              .OnDelete(DeleteBehavior.Cascade);
    }
}
