using BoutiquePOS.Domain.Entities.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Inventory;

public class InventoryLedgerConfiguration : IEntityTypeConfiguration<InventoryLedger>
{
    public void Configure(EntityTypeBuilder<InventoryLedger> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.TenantId).IsRequired();
        builder.Property(e => e.ProductVariantId).IsRequired();
        builder.Property(e => e.MovementType).IsRequired()
               .HasConversion<string>()
               .HasMaxLength(50);
        builder.Property(e => e.ReferenceId).IsRequired();
        builder.Property(e => e.QuantityBefore).IsRequired().HasPrecision(18, 3);
        builder.Property(e => e.QuantityChange).IsRequired().HasPrecision(18, 3);
        builder.Property(e => e.QuantityAfter).IsRequired().HasPrecision(18, 3);
        builder.Property(e => e.UnitCost).HasPrecision(18, 4);
        builder.Property(e => e.CostDelta).HasPrecision(18, 2);
        builder.Property(e => e.Reason).IsRequired().HasMaxLength(500);
        builder.Property(e => e.CreatedByUserId).IsRequired();
        builder.Property(e => e.OccurredAt).IsRequired();

        // Audit queries: filter by tenant + variant, or tenant + date range
        builder.HasIndex(e => new { e.TenantId, e.ProductVariantId });
        builder.HasIndex(e => new { e.TenantId, e.OccurredAt });

        builder.HasOne(e => e.ProductVariant)
               .WithMany(v => v.InventoryLedger)
               .HasForeignKey(e => e.ProductVariantId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable("inventory_ledger");
    }
}
