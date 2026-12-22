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
        // W4 slice 7: place the goods go back to, and the delivery the return belongs to.
        entity.Property(e => e.ReturnLocationKind).HasConversion<string>().HasMaxLength(20);
        entity.HasIndex(e => new { e.TenantId, e.DeliveryTaskId });
        entity.Property(e => e.TotalRefundableAmount).HasColumnType("numeric(18,2)");
        entity.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);

        // Tenant-scoped index for history queries
        entity.HasIndex(e => new { e.TenantId, e.ReturnDate });
        entity.HasIndex(e => new { e.TenantId, e.OriginalSaleId });

        // W2 slice 2a (GAP-W1-021): shop and counter where the return was taken.
        entity.HasOne<BoutiquePOS.Domain.Entities.Organization.Shop>()
              .WithMany()
              .HasForeignKey(e => e.ShopId)
              .OnDelete(DeleteBehavior.Restrict)
              .HasConstraintName("fk_sale_returns_shop");
        entity.HasOne<BoutiquePOS.Domain.Entities.Organization.Counter>()
              .WithMany()
              .HasForeignKey(e => e.CounterId)
              .OnDelete(DeleteBehavior.Restrict)
              .HasConstraintName("fk_sale_returns_counter");
        entity.HasIndex(e => new { e.TenantId, e.ShopId, e.ReturnDate })
              .HasDatabaseName("ix_sale_returns_tenant_shop_date");
        entity.HasIndex(e => e.CounterId)
              .HasDatabaseName("ix_sale_returns_counter");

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
