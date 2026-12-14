using BoutiquePOS.Domain.Entities.Returns;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Returns;

public class RefundReservationConfiguration : IEntityTypeConfiguration<RefundReservation>
{
    public void Configure(EntityTypeBuilder<RefundReservation> entity)
    {
        entity.HasKey(e => e.Id);

        entity.Property(e => e.ReservedQuantity).IsRequired().HasColumnType("numeric(18,3)");
        entity.Property(e => e.ReservedAmount).IsRequired().HasColumnType("numeric(18,2)");
        entity.Property(e => e.State).IsRequired().HasConversion<string>().HasMaxLength(20);
        entity.Property(e => e.ReservedAt).IsRequired();
        entity.Property(e => e.ResolvedAt);
        entity.Property(e => e.ResolvedByUserId);
        entity.Property(e => e.ResolutionReason).HasMaxLength(500);
        entity.Property(e => e.SettlementAttemptedAt);

        // C4 ADR 002 addendum (2026-12-04, A03): nullable, ProcessExchange-only.
        entity.Property(e => e.AllocationKind).HasConversion<string>().HasMaxLength(20);

        // Secondary race defense: at most one ACTIVE reservation per SaleReturnItem.
        // Terminal states are excluded so a failed/cancelled line can be re-reserved.
        // This does NOT close the top-level return race (two returns produce two
        // distinct SaleReturnItemIds) - SELECT ... FOR UPDATE on sale_items does.
        // See C4 ADR 002 §5.5.
        entity.HasIndex(e => e.SaleReturnItemId)
              .IsUnique()
              .HasFilter("\"State\" IN ('Pending', 'Unknown')");

        entity.HasIndex(e => new { e.TenantId, e.State });
        entity.HasIndex(e => new { e.TenantId, e.ReservedAt });

        entity.HasOne(e => e.SaleReturnItem)
              .WithMany()
              .HasForeignKey(e => e.SaleReturnItemId)
              .OnDelete(DeleteBehavior.Restrict);
    }
}
