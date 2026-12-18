using BoutiquePOS.Domain.Entities.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Inventory;

public class StockEntryConfiguration : IEntityTypeConfiguration<StockEntry>
{
    public void Configure(EntityTypeBuilder<StockEntry> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.TenantId).IsRequired();
        builder.Property(e => e.ProductVariantId).IsRequired();
        builder.Property(e => e.Quantity).IsRequired();
        builder.Property(e => e.CostPrice).IsRequired().HasColumnType("numeric(18,2)");
        builder.Property(e => e.ReferenceNumber).HasMaxLength(100);
        builder.Property(e => e.Notes).HasMaxLength(500);
        builder.Property(e => e.EntryDate).IsRequired();
        builder.Property(e => e.CreatedByUserId).IsRequired();

        // W1 slice 6c: unit snapshot (all null when no unit was chosen).
        builder.Property(e => e.EnteredUnitCode).HasMaxLength(10);
        builder.Property(e => e.EnteredUnitFactor).HasColumnType("numeric(18,6)");
        builder.Property(e => e.EnteredQuantity).HasColumnType("numeric(18,3)");

        builder.HasIndex(e => new { e.TenantId, e.ProductVariantId });
        builder.HasIndex(e => e.TenantId);

        builder.HasOne(e => e.ProductVariant)
               .WithMany(v => v.StockEntries)
               .HasForeignKey(e => e.ProductVariantId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable("stock_entries");
    }
}
