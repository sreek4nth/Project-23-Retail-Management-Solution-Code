using BoutiquePOS.Domain.Entities.Finance;
using BoutiquePOS.Domain.Entities.Shifts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Finance;

// W4 slice 4 (NR-18): shop expenses. The category is a plain label, not an account (DEC-07).
public class ExpenseConfiguration : IEntityTypeConfiguration<Expense>
{
    public void Configure(EntityTypeBuilder<Expense> builder)
    {
        builder.ToTable("expenses", t => t.HasCheckConstraint("ck_expenses_amount_positive", "\"Amount\" > 0"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Category).HasMaxLength(60).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(200);
        builder.Property(x => x.Reference).HasMaxLength(60);
        builder.Property(x => x.Amount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(x => x.PaymentMode).HasConversion<string>().HasMaxLength(50).IsRequired();
        builder.Property(x => x.BusinessDate).HasColumnType("date").IsRequired();
        builder.HasOne<Shift>().WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_expenses_shift");
        builder.HasOne<CashMovement>().WithMany().HasForeignKey(x => x.CashMovementId).OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_expenses_cash_movement");
        builder.HasIndex(x => new { x.TenantId, x.ShopId, x.BusinessDate });
        builder.HasIndex(x => x.CashMovementId).IsUnique().HasFilter("\"CashMovementId\" IS NOT NULL");
    }
}

// W4 slice 4 (NR-18, CTL-04): versioned DayBook closes; a version is never changed.
public class DayBookCloseConfiguration : IEntityTypeConfiguration<DayBookClose>
{
    public void Configure(EntityTypeBuilder<DayBookClose> builder)
    {
        builder.ToTable("daybook_closes");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.BusinessDate).HasColumnType("date").IsRequired();
        builder.Property(x => x.Note).HasMaxLength(500);
        builder.Property(x => x.ExpectedCash).HasColumnType("decimal(18,2)");
        builder.Property(x => x.CountedCash).HasColumnType("decimal(18,2)");
        builder.Property(x => x.Variance).HasColumnType("decimal(18,2)");
        builder.Property(x => x.TotalsJson).IsRequired();
        builder.HasIndex(x => new { x.TenantId, x.ShopId, x.BusinessDate, x.Version }).IsUnique();
    }
}

// W4 slice 5 (CTL-06): checks of UPI/card payments against the statement; one current check per payment.
public class TenderCheckConfiguration : IEntityTypeConfiguration<TenderCheck>
{
    public void Configure(EntityTypeBuilder<TenderCheck> builder)
    {
        builder.ToTable("tender_checks");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.SourceType).HasMaxLength(20).IsRequired();
        builder.Property(x => x.PaymentMode).HasConversion<string>().HasMaxLength(50).IsRequired();
        builder.Property(x => x.State).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.Amount).HasColumnType("decimal(18,2)");
        builder.Property(x => x.SettlementReference).HasMaxLength(60);
        builder.Property(x => x.Note).HasMaxLength(500);
        builder.HasIndex(x => new { x.TenantId, x.SourceType, x.SourceId })
            .IsUnique().HasFilter("\"IsCurrent\"").HasDatabaseName("ux_tender_checks_current");
        builder.HasIndex(x => new { x.TenantId, x.ShopId, x.CheckedAt });
        builder.HasIndex(x => new { x.TenantId, x.SettlementReference });
    }
}
