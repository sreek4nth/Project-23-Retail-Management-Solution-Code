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

        entity.HasIndex(e => new { e.TenantId, e.SaleReturnId });

        entity.HasOne(e => e.OriginalSaleItem)
              .WithMany()
              .HasForeignKey(e => e.OriginalSaleItemId)
              .OnDelete(DeleteBehavior.Restrict);
    }
}
