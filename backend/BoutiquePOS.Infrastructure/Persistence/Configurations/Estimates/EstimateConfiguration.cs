using BoutiquePOS.Domain.Entities.Estimates;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Estimates;

// W2 slice 6a (NR-08, NR-09): estimates and their priced lines.
public class EstimateConfiguration : IEntityTypeConfiguration<Estimate>
{
    public void Configure(EntityTypeBuilder<Estimate> builder)
    {
        builder.ToTable("estimates");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.EstimateNumber).HasMaxLength(30).IsRequired();
        builder.Property(e => e.Status).HasConversion<int>();
        builder.Property(e => e.OriginEstimateNumber).HasMaxLength(30);
        builder.Property(e => e.CustomerName).HasMaxLength(200);
        builder.Property(e => e.CustomerPhone).HasMaxLength(20);
        builder.Property(e => e.Notes).HasMaxLength(1000);
        builder.Property(e => e.SubTotal).HasColumnType("numeric(18,2)");
        builder.Property(e => e.TaxableTotal).HasColumnType("numeric(18,2)");
        builder.Property(e => e.GstTotal).HasColumnType("numeric(18,2)");
        builder.Property(e => e.GrandTotal).HasColumnType("numeric(18,2)");
        // Expected version: an update based on an older version changes no row (concurrency error).
        builder.Property(e => e.Version).IsConcurrencyToken();

        builder.HasIndex(e => new { e.TenantId, e.EstimateNumber }).IsUnique()
            .HasDatabaseName("ux_estimates_tenant_number");
        builder.HasIndex(e => new { e.TenantId, e.CreatedAt }).HasDatabaseName("ix_estimates_tenant_created");
        builder.HasIndex(e => e.OriginEstimateId).HasDatabaseName("ix_estimates_origin");

        builder.HasOne<Estimate>()
            .WithMany()
            .HasForeignKey(e => e.OriginEstimateId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_estimates_origin");
        builder.HasOne<BoutiquePOS.Domain.Entities.Organization.Shop>()
            .WithMany()
            .HasForeignKey(e => e.ShopId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_estimates_shop");

        builder.HasMany(e => e.Lines)
            .WithOne(l => l.Estimate)
            .HasForeignKey(l => l.EstimateId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class EstimateLineConfiguration : IEntityTypeConfiguration<EstimateLine>
{
    public void Configure(EntityTypeBuilder<EstimateLine> builder)
    {
        builder.ToTable("estimate_lines");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.ProductNameSnapshot).HasMaxLength(300).IsRequired();
        builder.Property(l => l.SkuSnapshot).HasMaxLength(100).IsRequired();
        builder.Property(l => l.HsnCodeSnapshot).HasMaxLength(20);
        builder.Property(l => l.Quantity).HasColumnType("numeric(18,3)");
        builder.Property(l => l.UnitPrice).HasColumnType("numeric(18,2)");
        builder.Property(l => l.RateName).HasMaxLength(50);
        builder.Property(l => l.EnteredUnitCode).HasMaxLength(10);
        builder.Property(l => l.EnteredUnitFactor).HasColumnType("numeric(18,6)");
        builder.Property(l => l.EnteredQuantity).HasColumnType("numeric(18,3)");
        builder.Property(l => l.GstRate).HasColumnType("numeric(5,2)");
        builder.Property(l => l.LineSubtotal).HasColumnType("numeric(18,2)");
        builder.Property(l => l.TaxableAmount).HasColumnType("numeric(18,2)");
        builder.Property(l => l.GstAmount).HasColumnType("numeric(18,2)");
        builder.Property(l => l.LineTotal).HasColumnType("numeric(18,2)");

        builder.HasIndex(l => new { l.EstimateId, l.LineNumber }).IsUnique()
            .HasDatabaseName("ux_estimate_lines_estimate_line");
        builder.HasIndex(l => l.ConvertedSaleId).HasDatabaseName("ix_estimate_lines_converted_sale");

        builder.HasOne<BoutiquePOS.Domain.Entities.Catalog.ProductVariant>()
            .WithMany()
            .HasForeignKey(l => l.ProductVariantId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_estimate_lines_variant");
        builder.HasOne<BoutiquePOS.Domain.Entities.Billing.Sale>()
            .WithMany()
            .HasForeignKey(l => l.ConvertedSaleId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_estimate_lines_sale");
    }
}
