using BoutiquePOS.Domain.Entities.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Catalog;

// W1 slice 7a: one row per item and slot (1 to 5), price 0 or more.
public class VariantRateTableConfiguration : IEntityTypeConfiguration<VariantRate>
{
    public void Configure(EntityTypeBuilder<VariantRate> builder)
    {
        builder.ToTable("variant_rates", t =>
        {
            t.HasCheckConstraint("ck_variant_rates_slot", "\"Slot\" BETWEEN 1 AND 5");
            t.HasCheckConstraint("ck_variant_rates_price", "\"Price\" >= 0");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TenantId).IsRequired();
        builder.Property(x => x.Price).HasColumnType("numeric(18,2)");
        builder.HasIndex(x => new { x.ProductVariantId, x.Slot })
            .IsUnique()
            .HasDatabaseName("uq_variant_rates_variant_slot");
        builder.HasOne(x => x.ProductVariant).WithMany().HasForeignKey(x => x.ProductVariantId).OnDelete(DeleteBehavior.Restrict);
    }
}

// W1 slice 7a: rate history, read newest first per item.
public class VariantRateChangeTableConfiguration : IEntityTypeConfiguration<VariantRateChange>
{
    public void Configure(EntityTypeBuilder<VariantRateChange> builder)
    {
        builder.ToTable("variant_rate_changes", t =>
            t.HasCheckConstraint("ck_variant_rate_changes_slot", "\"Slot\" BETWEEN 1 AND 5"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TenantId).IsRequired();
        builder.Property(x => x.OldPrice).HasColumnType("numeric(18,2)");
        builder.Property(x => x.NewPrice).HasColumnType("numeric(18,2)");
        builder.HasIndex(x => new { x.ProductVariantId, x.ChangedAt })
            .HasDatabaseName("ix_variant_rate_changes_variant_time");
        builder.HasOne<ProductVariant>().WithMany().HasForeignKey(x => x.ProductVariantId).OnDelete(DeleteBehavior.Restrict);
    }
}
