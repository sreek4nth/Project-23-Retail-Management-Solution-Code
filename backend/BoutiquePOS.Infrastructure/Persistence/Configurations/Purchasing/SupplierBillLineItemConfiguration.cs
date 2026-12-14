using BoutiquePOS.Domain.Entities.Purchasing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Purchasing;

public class SupplierBillLineItemConfiguration : IEntityTypeConfiguration<SupplierBillLineItem>
{
    public void Configure(EntityTypeBuilder<SupplierBillLineItem> builder)
    {
        builder.ToTable("supplier_bill_line_items");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.BilledQuantity).HasPrecision(18, 3);
        builder.Property(x => x.BilledUnitCost).HasPrecision(18, 4);
        builder.Property(x => x.LineSubTotal).HasPrecision(18, 2);
        builder.Property(x => x.LineTaxRate).HasPrecision(5, 4);
        builder.Property(x => x.LineTaxAmount).HasPrecision(18, 2);
        builder.Property(x => x.LineTotal).HasPrecision(18, 2);
        builder.Property(x => x.MatchedQuantity).HasPrecision(18, 3);
        builder.Property(x => x.MatchedUnitCost).HasPrecision(18, 4);
        builder.Property(x => x.VarianceQuantity).HasPrecision(18, 3);
        builder.Property(x => x.VarianceUnitCost).HasPrecision(18, 4);
        builder.Property(x => x.MatchState).HasConversion<string>().HasMaxLength(50).IsRequired();
        builder.HasOne(x => x.MatchedGoodsReceiptLineItem).WithMany().HasForeignKey(x => x.MatchedGoodsReceiptLineItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.SupplierBillId, x.LineNumber }).IsUnique();
        builder.HasIndex(x => x.MatchedGoodsReceiptLineItemId);
    }
}
