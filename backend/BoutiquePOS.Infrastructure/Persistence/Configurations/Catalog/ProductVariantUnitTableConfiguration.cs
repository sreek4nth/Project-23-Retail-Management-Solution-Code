using BoutiquePOS.Domain.Entities.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Catalog;

// W1 slice 6b: one base unit per variant, each unit at most once per variant, factor above 0
// (base unit factor exactly 1). Variants and units cannot be deleted while used here (Restrict).
public class ProductVariantUnitTableConfiguration : IEntityTypeConfiguration<ProductVariantUnit>
{
    public void Configure(EntityTypeBuilder<ProductVariantUnit> builder)
    {
        builder.ToTable("product_variant_units", t =>
        {
            t.HasCheckConstraint("ck_product_variant_units_factor_positive", "\"Factor\" > 0");
            t.HasCheckConstraint("ck_product_variant_units_base_factor_one", "NOT \"IsBase\" OR \"Factor\" = 1");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TenantId).IsRequired();
        builder.Property(x => x.Factor).HasColumnType("numeric(18,6)");

        builder.HasIndex(x => new { x.ProductVariantId, x.UnitOfMeasureId })
            .IsUnique()
            .HasDatabaseName("uq_product_variant_units_variant_unit");
        builder.HasIndex(x => x.ProductVariantId)
            .IsUnique()
            .HasFilter("\"IsBase\"")
            .HasDatabaseName("uq_product_variant_units_one_base");
        builder.HasIndex(x => x.UnitOfMeasureId).HasDatabaseName("ix_product_variant_units_unit");

        builder.HasOne(x => x.ProductVariant).WithMany().HasForeignKey(x => x.ProductVariantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.UnitOfMeasure).WithMany().HasForeignKey(x => x.UnitOfMeasureId).OnDelete(DeleteBehavior.Restrict);
    }
}
