using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Shifts;

/// <summary>
/// C4 Phase E: EF Core configuration for CashMovement (ADR 005 D8, 3.1, 3.4).
/// Manual movements only (PaidIn/PaidOut); sale/refund/collection/supplier-payment
/// cash is derived at reconciliation time from ledgers. Amount must be positive;
/// Reason = Other requires a non-empty ReasonDetail (both as check constraints).
/// </summary>
public class CashMovementConfiguration : IEntityTypeConfiguration<CashMovement>
{
    public void Configure(EntityTypeBuilder<CashMovement> builder)
    {
        builder.ToTable("cash_movements", t =>
        {
            t.HasCheckConstraint("ck_cash_movements_amount_positive", "\"Amount\" > 0");
            t.HasCheckConstraint("ck_cash_movements_other_reason", "\"Reason\" <> 5 OR (\"ReasonDetail\" IS NOT NULL AND LENGTH(\"ReasonDetail\") > 0)");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.TenantId).IsRequired();
        builder.Property(x => x.ShiftId).IsRequired();

        builder.Property(x => x.Type).IsRequired().HasConversion<int>();

        builder.Property(x => x.Reason).IsRequired().HasConversion<int>();

        builder.Property(x => x.Amount).IsRequired().HasColumnType("decimal(18,2)");

        builder.Property(x => x.ReasonDetail).HasMaxLength(500);

        builder.Property(x => x.BusinessDate).IsRequired().HasColumnType("date");

        builder.Property(x => x.OccurredAt).IsRequired();

        builder.Property(x => x.RecordedByUserId).IsRequired();

        builder.HasOne<Shift>()
            .WithMany()
            .HasForeignKey(x => x.ShiftId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_cash_movements_shift");

        builder.HasOne<BoutiquePOS.Domain.Entities.User>()
            .WithMany()
            .HasForeignKey(x => x.RecordedByUserId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_cash_movements_recorded_by_user");

        builder.HasIndex(x => new { x.TenantId, x.ShiftId, x.OccurredAt })
            .HasDatabaseName("ix_cash_movements_tenant_shift_occurred");

        builder.HasIndex(x => new { x.TenantId, x.BusinessDate })
            .HasDatabaseName("ix_cash_movements_tenant_businessdate");
    }
}