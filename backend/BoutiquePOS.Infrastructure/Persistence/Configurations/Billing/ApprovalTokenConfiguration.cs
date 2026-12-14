using BoutiquePOS.Domain.Entities.Billing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Billing;

public class ApprovalTokenConfiguration : IEntityTypeConfiguration<ApprovalToken>
{
    public void Configure(EntityTypeBuilder<ApprovalToken> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.CashierUserId).IsRequired();
        builder.Property(e => e.ManagerUserId).IsRequired();
        builder.Property(e => e.IssuedAt).IsRequired();
        builder.Property(e => e.ExpiresAt).IsRequired();
        builder.Property(e => e.Purpose).HasConversion<string>().HasMaxLength(50).IsRequired();
        builder.Property(e => e.ReferenceEntityType).HasMaxLength(50);
        builder.Property(e => e.ApprovedPayloadHash).HasMaxLength(64);

        // Fast lookup for consumption: find unused, unexpired tokens by cashier
        builder.HasIndex(e => new { e.TenantId, e.CashierUserId, e.ConsumedAt });

        // C4 ADR 003 §16: one ACTIVE (unconsumed, not superseded) token per reference entity.
        // Once consumed - or superseded after expiring unused (C4 NEW-4) - a new token may be
        // issued against the same entity.
        builder.HasIndex(e => new { e.ReferenceEntityType, e.ReferenceEntityId })
               .IsUnique()
               .HasFilter("\"ReferenceEntityId\" IS NOT NULL AND \"ConsumedAt\" IS NULL AND \"SupersededAt\" IS NULL");

        builder.ToTable("approval_tokens");
    }
}
