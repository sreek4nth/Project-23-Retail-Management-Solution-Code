using BoutiquePOS.Domain.Entities.Returns;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Returns;

public class SaleReturnItemConfiguration : IEntityTypeConfiguration<SaleReturnItem>
{
    public void Configure(EntityTypeBuilder<SaleReturnItem> entity)
    {
        entity.HasKey(e => e.Id);

        entity.Property(e => e.UnitPrice).HasColumnType("numeric(18,2)");
        entity.Property(e => e.LineTotal).HasColumnType("numeric(18,2)");
        entity.Property(e => e.UnitCostSnapshot).HasColumnType("numeric(18,4)");
        entity.Property(e => e.GstRateSnapshot).HasColumnType("numeric(5,2)");
        entity.Property(e => e.GstAmountSnapshot).HasColumnType("numeric(18,2)");
        entity.Property(e => e.TaxableAmountSnapshot).HasColumnType("numeric(18,2)");
        entity.Property(e => e.TaxInclusiveSnapshot);
        // W2 slice 4b: unit of the return (same sizes as the sale line).
        entity.Property(e => e.EnteredUnitCode).HasMaxLength(10);
        entity.Property(e => e.EnteredUnitFactor).HasColumnType("numeric(18,6)");
        entity.Property(e => e.EnteredQuantity).HasColumnType("numeric(18,3)");

        entity.HasIndex(e => new { e.TenantId, e.SaleReturnId });

        entity.HasOne(e => e.OriginalSaleItem)
              .WithMany()
              .HasForeignKey(e => e.OriginalSaleItemId)
              .OnDelete(DeleteBehavior.Restrict);
    }
}
