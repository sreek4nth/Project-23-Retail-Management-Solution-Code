using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Inventory;

// W2 slice 8a/8b: stock by place and stock transfers.
public class LocationStockConfiguration : IEntityTypeConfiguration<LocationStock>
{
    public void Configure(EntityTypeBuilder<LocationStock> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.LocationKind).IsRequired().HasConversion<string>().HasMaxLength(10);
        builder.Property(e => e.QuantityOnHand).IsRequired().HasPrecision(18, 3);
        // One row per item and place; the upsert in StockPlacement relies on this index.
        builder.HasIndex(e => new { e.TenantId, e.ProductVariantId, e.LocationKind, e.LocationId }).IsUnique();
        builder.HasIndex(e => new { e.TenantId, e.LocationKind, e.LocationId });
        builder.HasOne<ProductVariant>().WithMany().HasForeignKey(e => e.ProductVariantId).OnDelete(DeleteBehavior.Restrict);
        builder.ToTable("location_stocks");
    }
}

public class LocationStockMovementConfiguration : IEntityTypeConfiguration<LocationStockMovement>
{
    public void Configure(EntityTypeBuilder<LocationStockMovement> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.LocationKind).IsRequired().HasConversion<string>().HasMaxLength(10);
        builder.Property(e => e.QuantityChange).IsRequired().HasPrecision(18, 3);
        builder.Property(e => e.QuantityAfter).IsRequired().HasPrecision(18, 3);
        builder.Property(e => e.Source).IsRequired().HasMaxLength(30);
        builder.Property(e => e.Note).HasMaxLength(300);
        builder.HasIndex(e => new { e.TenantId, e.LocationKind, e.LocationId, e.OccurredAt });
        builder.HasIndex(e => new { e.TenantId, e.ProductVariantId, e.OccurredAt });
        builder.HasOne<ProductVariant>().WithMany().HasForeignKey(e => e.ProductVariantId).OnDelete(DeleteBehavior.Restrict);
        builder.ToTable("location_stock_movements");
    }
}

public class StockTransferConfiguration : IEntityTypeConfiguration<StockTransfer>
{
    public void Configure(EntityTypeBuilder<StockTransfer> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.TransferNumber).IsRequired().HasMaxLength(30);
        builder.Property(e => e.FromKind).IsRequired().HasConversion<string>().HasMaxLength(10);
        builder.Property(e => e.ToKind).IsRequired().HasConversion<string>().HasMaxLength(10);
        builder.Property(e => e.Note).HasMaxLength(500);
        builder.HasIndex(e => new { e.TenantId, e.TransferNumber }).IsUnique();
        builder.HasIndex(e => new { e.TenantId, e.PostedAt });
        builder.HasMany(e => e.Lines).WithOne().HasForeignKey(l => l.StockTransferId).OnDelete(DeleteBehavior.Cascade);
        builder.ToTable("stock_transfers");
    }
}

public class StockTransferLineConfiguration : IEntityTypeConfiguration<StockTransferLine>
{
    public void Configure(EntityTypeBuilder<StockTransferLine> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.ProductName).IsRequired().HasMaxLength(300);
        builder.Property(e => e.Sku).IsRequired().HasMaxLength(100);
        builder.Property(e => e.Quantity).IsRequired().HasPrecision(18, 3);
        builder.HasIndex(e => new { e.StockTransferId, e.LineNumber }).IsUnique();
        builder.HasOne<ProductVariant>().WithMany().HasForeignKey(e => e.ProductVariantId).OnDelete(DeleteBehavior.Restrict);
        builder.ToTable("stock_transfer_lines");
    }
}

// W2 slice 8c: stock counts and minimum stock per place.
public class StockCountConfiguration : IEntityTypeConfiguration<StockCount>
{
    public void Configure(EntityTypeBuilder<StockCount> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.CountNumber).IsRequired().HasMaxLength(30);
        builder.Property(e => e.LocationKind).IsRequired().HasConversion<string>().HasMaxLength(10);
        builder.Property(e => e.Status).IsRequired().HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Note).HasMaxLength(500);
        builder.Property(e => e.DecisionNote).HasMaxLength(500);
        builder.HasIndex(e => new { e.TenantId, e.CountNumber }).IsUnique();
        builder.HasIndex(e => new { e.TenantId, e.Status, e.SubmittedAt });
        builder.HasMany(e => e.Lines).WithOne().HasForeignKey(l => l.StockCountId).OnDelete(DeleteBehavior.Cascade);
        builder.ToTable("stock_counts");
    }
}

public class StockCountLineConfiguration : IEntityTypeConfiguration<StockCountLine>
{
    public void Configure(EntityTypeBuilder<StockCountLine> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.ProductName).IsRequired().HasMaxLength(300);
        builder.Property(e => e.Sku).IsRequired().HasMaxLength(100);
        builder.Property(e => e.SystemQuantity).IsRequired().HasPrecision(18, 3);
        builder.Property(e => e.CountedQuantity).IsRequired().HasPrecision(18, 3);
        builder.Property(e => e.Difference).IsRequired().HasPrecision(18, 3);
        builder.HasIndex(e => new { e.StockCountId, e.LineNumber }).IsUnique();
        builder.HasOne<ProductVariant>().WithMany().HasForeignKey(e => e.ProductVariantId).OnDelete(DeleteBehavior.Restrict);
        builder.ToTable("stock_count_lines");
    }
}

public class PlaceMinimumStockConfiguration : IEntityTypeConfiguration<PlaceMinimumStock>
{
    public void Configure(EntityTypeBuilder<PlaceMinimumStock> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.LocationKind).IsRequired().HasConversion<string>().HasMaxLength(10);
        builder.Property(e => e.MinimumQuantity).IsRequired().HasPrecision(18, 3);
        builder.HasIndex(e => new { e.TenantId, e.ProductVariantId, e.LocationKind, e.LocationId }).IsUnique();
        builder.HasIndex(e => new { e.TenantId, e.LocationKind, e.LocationId });
        builder.HasOne<ProductVariant>().WithMany().HasForeignKey(e => e.ProductVariantId).OnDelete(DeleteBehavior.Restrict);
        builder.ToTable("place_minimum_stocks");
    }
}
