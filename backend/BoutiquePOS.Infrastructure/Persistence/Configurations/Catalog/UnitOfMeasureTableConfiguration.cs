using BoutiquePOS.Domain.Entities.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Catalog;

// W1 slice 6a: unit codes are unique per tenant. Units are deactivated, never deleted.
public class UnitOfMeasureTableConfiguration : IEntityTypeConfiguration<UnitOfMeasure>
{
    public void Configure(EntityTypeBuilder<UnitOfMeasure> builder)
    {
        builder.ToTable("units_of_measure", t =>
            t.HasCheckConstraint("ck_units_of_measure_decimal_places", "\"DecimalPlaces\" BETWEEN 0 AND 3"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TenantId).IsRequired();
        builder.Property(x => x.Code).IsRequired().HasMaxLength(10);
        builder.Property(x => x.Name).IsRequired().HasMaxLength(50);
        builder.HasIndex(x => new { x.TenantId, x.Code })
            .IsUnique()
            .HasDatabaseName("uq_units_of_measure_tenant_code");
    }
}
