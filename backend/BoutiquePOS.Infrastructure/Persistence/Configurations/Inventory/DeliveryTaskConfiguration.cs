using BoutiquePOS.Domain.Entities.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Inventory;

// W4 slice 6 (NR-03, NR-14): cross-shop delivery tasks, their lines and their history.
public class DeliveryTaskConfiguration : IEntityTypeConfiguration<DeliveryTask>
{
    public void Configure(EntityTypeBuilder<DeliveryTask> builder)
    {
        builder.ToTable("delivery_tasks");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TaskNumber).HasMaxLength(40).IsRequired();
        builder.Property(x => x.InvoiceNumber).HasMaxLength(60).IsRequired();
        builder.Property(x => x.SupplyingKind).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.State).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.CustomerName).HasMaxLength(200);
        builder.Property(x => x.CustomerMobile).HasMaxLength(20);
        builder.Property(x => x.DeliveryAddress).HasMaxLength(500);
        builder.Property(x => x.Note).HasMaxLength(500);
        builder.Property(x => x.LastFailureReason).HasMaxLength(500);
        builder.Property(x => x.ReceivedBy).HasMaxLength(200);
        builder.Property(x => x.CancelReason).HasMaxLength(500);
        builder.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.DeliveryTaskId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.TenantId, x.TaskNumber }).IsUnique();
        builder.HasIndex(x => new { x.TenantId, x.SaleId });
        builder.HasIndex(x => new { x.TenantId, x.SupplyingShopId, x.State });
        builder.HasIndex(x => new { x.TenantId, x.IssuingShopId, x.State });
    }
}

public class DeliveryTaskLineConfiguration : IEntityTypeConfiguration<DeliveryTaskLine>
{
    public void Configure(EntityTypeBuilder<DeliveryTaskLine> builder)
    {
        builder.ToTable("delivery_task_lines");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.ProductName).HasMaxLength(300);
        builder.Property(x => x.Sku).HasMaxLength(100);
        builder.Property(x => x.UnitCode).HasMaxLength(20);
        builder.Property(x => x.Quantity).HasPrecision(18, 3);
        builder.HasIndex(x => new { x.TenantId, x.SaleItemId });
    }
}

public class DeliveryTaskEventConfiguration : IEntityTypeConfiguration<DeliveryTaskEvent>
{
    public void Configure(EntityTypeBuilder<DeliveryTaskEvent> builder)
    {
        builder.ToTable("delivery_task_events");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasMaxLength(40).IsRequired();
        builder.Property(x => x.Note).HasMaxLength(500);
        builder.HasOne<DeliveryTask>().WithMany().HasForeignKey(x => x.DeliveryTaskId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.TenantId, x.DeliveryTaskId, x.At });
    }
}
