using BoutiquePOS.Domain.Entities.Billing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Billing;

public class SalesInventoryMovementConfiguration : IEntityTypeConfiguration<SalesInventoryMovement>
{
    public void Configure(EntityTypeBuilder<SalesInventoryMovement> builder)
    {
        builder.HasKey(e => e.Id);
        
        builder.Property(e => e.QuantityDeducted).HasPrecision(18, 3);

        builder.ToTable("sales_inventory_movements");
    }
}