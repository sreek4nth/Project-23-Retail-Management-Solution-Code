using BoutiquePOS.Domain.Entities.Shifts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Shifts;

/// <summary>
/// C4 Phase E: EF Core configuration for ShiftClose (ADR 005 D6, D7, 3.1, 3.4, 5b).
/// Versioned close records - each close writes a new row; re-close after reopen
/// sets SupersedesCloseId to the prior close (self-FK). Unique (ShiftId, Version)
/// prevents a concurrent close writing Version = 1 twice. Variance is stored and
/// asserted equal to CountedCash - ExpectedCash via check constraint.
/// </summary>
public class ShiftCloseConfiguration : IEntityTypeConfiguration<ShiftClose>
{
    public void Configure(EntityTypeBuilder<ShiftClose> builder)
    {
        builder.ToTable("shift_closes", t =>
        {
            t.HasCheckConstraint("ck_shift_closes_variance", "\"Variance\" = \"CountedCash\" - \"ExpectedCash\"");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.TenantId).IsRequired();
        builder.Property(x => x.ShiftId).IsRequired();
        builder.Property(x => x.Version).IsRequired();

        builder.Property(x => x.ExpectedCash).IsRequired().HasColumnType("decimal(18,2)");
        builder.Property(x => x.CountedCash).IsRequired().HasColumnType("decimal(18,2)");
        builder.Property(x => x.Variance).IsRequired().HasColumnType("decimal(18,2)");

        builder.Property(x => x.VarianceReason).HasMaxLength(500);
        builder.Property(x => x.BusinessDatesTouched).IsRequired().HasMaxLength(200);

        builder.Property(x => x.ClosedAt).IsRequired();
        builder.Property(x => x.ClosedByUserId).IsRequired();

        builder.HasOne<Shift>()
            .WithMany()
            .HasForeignKey(x => x.ShiftId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_shift_closes_shift");

        builder.HasOne<ShiftClose>()
            .WithMany()
            .HasForeignKey(x => x.SupersedesCloseId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_shift_closes_supersedes");

        builder.HasOne<BoutiquePOS.Domain.Entities.Billing.ApprovalToken>()
            .WithMany()
            .HasForeignKey(x => x.VarianceApprovalTokenId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_shift_closes_variance_approval_token");

        builder.HasOne<BoutiquePOS.Domain.Entities.User>()
            .WithMany()
            .HasForeignKey(x => x.ClosedByUserId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_shift_closes_closed_by_user");

        builder.HasIndex(x => new { x.ShiftId, x.Version })
            .IsUnique()
            .HasDatabaseName("uq_shift_closes_shift_version");

        builder.HasIndex(x => new { x.TenantId, x.ClosedAt })
            .HasDatabaseName("ix_shift_closes_tenant_closedat");
    }
}