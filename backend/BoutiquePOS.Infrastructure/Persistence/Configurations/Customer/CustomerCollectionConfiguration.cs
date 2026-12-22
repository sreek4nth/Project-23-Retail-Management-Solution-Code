using BoutiquePOS.Domain.Entities.Customer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Customer;

public class CustomerCollectionConfiguration : IEntityTypeConfiguration<Domain.Entities.Customer.CustomerCollection>
{
    public void Configure(EntityTypeBuilder<Domain.Entities.Customer.CustomerCollection> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.Amount)
               .HasColumnType("numeric(18,2)");

        builder.Property(e => e.AppliedAmount)
               .HasColumnType("numeric(18,2)");

        builder.Property(e => e.UnappliedAmount)
               .HasColumnType("numeric(18,2)");

        builder.Property(e => e.PaymentMode)
               .HasConversion<int>();

        builder.Property(e => e.ReferenceNumber)
               .HasMaxLength(100);

        // Query patterns: per-customer history, reversal lookups.
        builder.HasIndex(e => new { e.TenantId, e.CustomerId, e.CollectedAt });
        builder.HasIndex(e => new { e.TenantId, e.LegalEntityId });   // W4 slice 1
        builder.HasIndex(e => new { e.TenantId, e.ReversedAt });

        // C4 P0-6: shift attribution.
        builder.HasIndex(e => new { e.TenantId, e.ShiftId });
        builder.HasOne<BoutiquePOS.Domain.Entities.Shifts.Shift>()
            .WithMany()
            .HasForeignKey(e => e.ShiftId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_customer_collections_shift");

        // Idempotency: unique per tenant when key is provided.
        builder.HasIndex(e => new { e.TenantId, e.IdempotencyKey })
               .IsUnique()
               .HasFilter("\"IdempotencyKey\" IS NOT NULL");

        builder.HasOne(e => e.Customer)
               .WithMany()
               .HasForeignKey(e => e.CustomerId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.ReversalApprovalToken)
               .WithMany()
               .HasForeignKey(e => e.ReversalApprovalTokenId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable("customer_collections");
    }
}