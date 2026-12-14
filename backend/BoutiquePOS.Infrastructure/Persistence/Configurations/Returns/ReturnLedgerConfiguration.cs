using BoutiquePOS.Domain.Entities.Returns;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Returns;

public class ReturnLedgerConfiguration : IEntityTypeConfiguration<ReturnLedger>
{
    public void Configure(EntityTypeBuilder<ReturnLedger> entity)
    {
        entity.HasKey(e => e.Id);

        entity.Property(e => e.UnitPrice).HasColumnType("numeric(18,2)");
        entity.Property(e => e.LineRefundAmount).HasColumnType("numeric(18,2)");
        entity.Property(e => e.ReturnReason).IsRequired().HasMaxLength(500);
        entity.Property(e => e.MovementType).HasConversion<string>().HasMaxLength(20);

        // Audit queries: by return, by product, by date
        entity.HasIndex(e => new { e.TenantId, e.SaleReturnId });
        entity.HasIndex(e => new { e.TenantId, e.ProductVariantId });
        entity.HasIndex(e => new { e.TenantId, e.OccurredAt });

        // ReturnLedger rows are immutable — no cascading deletes
        entity.HasOne(e => e.SaleReturn)
              .WithMany()
              .HasForeignKey(e => e.SaleReturnId)
              .OnDelete(DeleteBehavior.Restrict);
    }
}
