using BoutiquePOS.Domain.Entities.Returns;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Returns;

public class RefundTransactionConfiguration : IEntityTypeConfiguration<RefundTransaction>
{
    public void Configure(EntityTypeBuilder<RefundTransaction> entity)
    {
        entity.HasKey(e => e.Id);

        entity.Property(e => e.RefundAmount).HasColumnType("numeric(18,2)");
        entity.Property(e => e.RefundMode).HasConversion<string>().HasMaxLength(20);
        entity.Property(e => e.ReferenceNumber).HasMaxLength(200);

        // C4 P1-E: confirmation lifecycle, independent of RefundReservation.State.
        entity.Property(e => e.ConfirmationStatus).IsRequired().HasConversion<string>().HasMaxLength(20);
        entity.Property(e => e.ConfirmationNote).HasMaxLength(500);

        // C4 P0-3: a SaleReturn may have one RefundTransaction PER RESERVATION
        // (multi-line returns). The previous unique index on SaleReturnId made the
        // second line's settlement fail. Uniqueness is now:
        //   - per reservation: unique RefundReservationId (below), and
        //   - legacy whole-return refunds (RefundReservationId IS NULL): at most one
        //     per SaleReturn, via this partial unique index.
        entity.HasIndex(e => e.SaleReturnId)
              .IsUnique()
              .HasFilter("\"RefundReservationId\" IS NULL")
              .HasDatabaseName("ux_refund_transactions_legacy_one_per_return");
        entity.HasIndex(e => new { e.TenantId, e.SaleReturnId });
        entity.HasIndex(e => new { e.TenantId, e.RefundedAt });

        // C4 Phase B - link to the specific reservation this refund settles.
        // Nullable for legacy whole-return refunds; unique when present so one
        // reservation cannot be settled twice. See ADR 002 Amendment 1.
        entity.HasOne(e => e.RefundReservation)
              .WithMany()
              .HasForeignKey(e => e.RefundReservationId)
              .OnDelete(DeleteBehavior.Restrict);

        entity.HasIndex(e => e.RefundReservationId)
              .IsUnique()
              .HasFilter("\"RefundReservationId\" IS NOT NULL");

        // C4 P0-6: shift attribution.
        entity.HasIndex(e => new { e.TenantId, e.ShiftId });
        entity.HasOne<BoutiquePOS.Domain.Entities.Shifts.Shift>()
              .WithMany()
              .HasForeignKey(e => e.ShiftId)
              .OnDelete(DeleteBehavior.Restrict)
              .HasConstraintName("fk_refund_transactions_shift");
    }
}
