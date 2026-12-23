using BoutiquePOS.Domain.Entities.Bulk;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Bulk;

// W5 slice 4: bulk job receipts (import / export) with their rejection log.
public class BulkJobConfiguration : IEntityTypeConfiguration<BulkJob>
{
    public void Configure(EntityTypeBuilder<BulkJob> builder)
    {
        builder.ToTable("bulk_jobs");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Kind).IsRequired().HasMaxLength(30);
        builder.Property(e => e.Status).IsRequired().HasMaxLength(20);
        builder.Property(e => e.FileName).HasMaxLength(200);
        builder.Property(e => e.OperationKey).HasMaxLength(64);
        builder.Property(e => e.ScopeLabel).IsRequired().HasMaxLength(300);
        builder.Property(e => e.Error).HasMaxLength(500);
        builder.Property(e => e.RejectionsJson).IsRequired();
        builder.HasIndex(e => new { e.TenantId, e.StartedAt });
    }
}
