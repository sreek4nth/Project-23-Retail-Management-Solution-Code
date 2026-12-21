using BoutiquePOS.Domain.Entities.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Operations;

// W2 slice 7: operation attempts (see OperationAttempt).
public class OperationAttemptConfiguration : IEntityTypeConfiguration<OperationAttempt>
{
    public void Configure(EntityTypeBuilder<OperationAttempt> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.TenantId).IsRequired();
        builder.Property(e => e.OperationKey).IsRequired().HasMaxLength(64);
        builder.Property(e => e.OperationType).IsRequired().HasMaxLength(50);
        builder.Property(e => e.Status).IsRequired().HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.CorrelationId).HasMaxLength(100);
        builder.Property(e => e.ErrorCode).HasMaxLength(100);
        builder.Property(e => e.ErrorMessage).HasMaxLength(300);

        // One row per key and type; a retry with the same key updates it (journal upsert).
        builder.HasIndex(e => new { e.TenantId, e.OperationType, e.OperationKey }).IsUnique();
        builder.HasIndex(e => new { e.TenantId, e.LastAttemptAt });
        builder.HasIndex(e => new { e.TenantId, e.CorrelationId });

        builder.ToTable("operation_attempts");
    }
}
