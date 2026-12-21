using BoutiquePOS.Domain.Entities.Billing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Billing;

public class SaleItemConfiguration : IEntityTypeConfiguration<SaleItem>
{
    public void Configure(EntityTypeBuilder<SaleItem> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.Quantity).HasPrecision(18, 3);
        builder.Property(e => e.UnitPrice).HasColumnType("numeric(18,2)");
        builder.Property(e => e.ListUnitPriceSnapshot).HasColumnType("numeric(18,2)");
        builder.Property(e => e.RateNameSnapshot).HasMaxLength(30); // W1 slice 7c
        builder.Property(e => e.LineDiscountValue).HasColumnType("numeric(18,2)");
        builder.Property(e => e.LineDiscountAmount).HasColumnType("numeric(18,2)");
        builder.Property(e => e.GstRate).HasColumnType("numeric(5,2)");
        builder.Property(e => e.TaxableAmount).HasColumnType("numeric(18,2)");
        builder.Property(e => e.GstAmount).HasColumnType("numeric(18,2)");
        builder.Property(e => e.UnitCostSnapshot).HasColumnType("numeric(18,4)");
        builder.Property(e => e.LineTotal).HasColumnType("numeric(18,2)");
        // W2 slice 4a: unit the line was sold in (same sizes as Stock Entry / PO lines).
        builder.Property(e => e.EnteredUnitCode).HasMaxLength(10);
        builder.Property(e => e.EnteredUnitFactor).HasColumnType("numeric(18,6)");
        builder.Property(e => e.EnteredQuantity).HasColumnType("numeric(18,3)");

        builder.HasOne(e => e.ProductVariant)
               .WithMany()
               .HasForeignKey(e => e.ProductVariantId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable("sale_items");
    }
}
