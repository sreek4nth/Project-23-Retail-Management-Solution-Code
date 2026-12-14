using BoutiquePOS.Domain.Entities.Billing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Billing;

public class PostedOperationConfiguration : IEntityTypeConfiguration<PostedOperation>
{
    public void Configure(EntityTypeBuilder<PostedOperation> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.TenantId).IsRequired();
        builder.Property(e => e.OperationKey).IsRequired().HasMaxLength(64);
        builder.Property(e => e.OperationType).IsRequired().HasMaxLength(50);
        builder.Property(e => e.RequestFingerprint).IsRequired().HasMaxLength(64);
        builder.Property(e => e.ResponseJson).IsRequired();

        // The unique index is what serialises two requests that carry the same key:
        // the second INSERT waits until the first transaction commits or rolls back.
        builder.HasIndex(e => new { e.TenantId, e.OperationKey }).IsUnique();

        builder.ToTable("posted_operations");
    }
}