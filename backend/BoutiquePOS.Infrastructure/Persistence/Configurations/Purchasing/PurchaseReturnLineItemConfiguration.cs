using BoutiquePOS.Domain.Entities.Purchasing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Purchasing;

public class PurchaseReturnLineItemConfiguration : IEntityTypeConfiguration<PurchaseReturnLineItem>
{
    public void Configure(EntityTypeBuilder<PurchaseReturnLineItem> builder)
    {
        builder.ToTable("purchase_return_line_items");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.ReturnedQuantity).HasPrecision(18, 3);
        builder.Property(x => x.UnitCost).HasPrecision(18, 4);
        builder.Property(x => x.CostValue).HasPrecision(18, 2);
        builder.Property(x => x.EstimatedReason).HasMaxLength(500);
        builder.HasIndex(x => new { x.PurchaseReturnId, x.LineNumber }).IsUnique();
    }
}
