using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Shifts;

/// <summary>
/// C4 Phase E: EF Core configuration for Shift (ADR 005 D1, D2, D7, 3.1, 3.4).
/// Partial unique index enforces one open shift per (TenantId, StoreId, CashierUserId).
/// CurrentCloseId is a scalar pointer to shift_closes; the actual FK is declared
/// on the dependent side (ShiftCloseConfiguration) to avoid circular FK churn
/// between the two configs. No backfill of CurrentCloseId (shifts start fresh).
/// </summary>
public class ShiftConfiguration : IEntityTypeConfiguration<Shift>
{
    public void Configure(EntityTypeBuilder<Shift> builder)
    {
        builder.ToTable("shifts");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.TenantId).IsRequired();
        builder.Property(x => x.StoreId).IsRequired();
        builder.Property(x => x.CashierUserId).IsRequired();
        builder.Property(x => x.OpenedByUserId).IsRequired();

        builder.Property(x => x.OpenedAt).IsRequired();
        builder.Property(x => x.BusinessDate).IsRequired().HasColumnType("date");

        builder.Property(x => x.OpeningFloat).IsRequired().HasColumnType("decimal(18,2)");

        builder.Property(x => x.Status)
            .IsRequired()
            .HasConversion<int>()
            .HasDefaultValue(ShiftStatus.Open);

        builder.Property(x => x.CurrentCloseId);

        builder.Property(x => x.ReopenReason).HasMaxLength(500);

        builder.HasOne<BoutiquePOS.Domain.Entities.User>()
            .WithMany()
            .HasForeignKey(x => x.CashierUserId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_shifts_cashier_user");

        builder.HasOne<BoutiquePOS.Domain.Entities.User>()
            .WithMany()
            .HasForeignKey(x => x.OpenedByUserId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_shifts_opened_by_user");

        builder.HasOne<BoutiquePOS.Domain.Entities.User>()
            .WithMany()
            .HasForeignKey(x => x.ClosedByUserId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_shifts_closed_by_user");

        builder.HasOne<BoutiquePOS.Domain.Entities.User>()
            .WithMany()
            .HasForeignKey(x => x.ReopenedByUserId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_shifts_reopened_by_user");

        builder.HasOne<BoutiquePOS.Domain.Entities.Billing.ApprovalToken>()
            .WithMany()
            .HasForeignKey(x => x.ReopenApprovalTokenId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_shifts_reopen_approval_token");

        // C4 P0-6: one store per shop, so at most one open shift per cashier
        // (previously per store+cashier, which let one cashier hold two drawers).
        builder.HasIndex(x => new { x.TenantId, x.CashierUserId })
            .IsUnique()
            .HasFilter("\"Status\" = 0")
            .HasDatabaseName("uq_shifts_open_per_cashier");

        builder.HasIndex(x => new { x.TenantId, x.BusinessDate, x.StoreId })
            .HasDatabaseName("ix_shifts_tenant_businessdate_store");

        // W2 slice 2a (GAP-W1-021): shift opened at a W1 shop and counter.
        builder.HasOne<BoutiquePOS.Domain.Entities.Organization.Shop>()
            .WithMany()
            .HasForeignKey(x => x.ShopId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_shifts_shop");
        builder.HasOne<BoutiquePOS.Domain.Entities.Organization.Counter>()
            .WithMany()
            .HasForeignKey(x => x.CounterId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_shifts_counter");
        builder.HasIndex(x => new { x.TenantId, x.ShopId, x.BusinessDate })
            .HasDatabaseName("ix_shifts_tenant_shop_businessdate");
        builder.HasIndex(x => x.CounterId)
            .HasDatabaseName("ix_shifts_counter");
    }
}