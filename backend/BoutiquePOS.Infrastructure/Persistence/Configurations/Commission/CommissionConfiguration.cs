using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Commission;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Commission;

// W5 slice 1 (NR-19): painters, bill links, versioned commission rules, the signed commission ledger and payouts.
public class PainterConfiguration : IEntityTypeConfiguration<Painter>
{
    public void Configure(EntityTypeBuilder<Painter> builder)
    {
        builder.ToTable("painters");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(80).IsRequired();
        builder.Property(x => x.Mobile).HasMaxLength(15);
        builder.Property(x => x.Note).HasMaxLength(200);
        builder.HasIndex(x => new { x.TenantId, x.Mobile }).IsUnique().HasFilter("\"Mobile\" IS NOT NULL");
        builder.HasIndex(x => new { x.TenantId, x.Name });
    }
}

public class PainterSaleLinkConfiguration : IEntityTypeConfiguration<PainterSaleLink>
{
    public void Configure(EntityTypeBuilder<PainterSaleLink> builder)
    {
        builder.ToTable("painter_sale_links");
        builder.HasKey(x => x.Id);
        builder.HasOne<Sale>().WithMany().HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_painter_sale_links_sale");
        builder.HasOne<Painter>().WithMany().HasForeignKey(x => x.PainterId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_painter_sale_links_painter");
        builder.HasIndex(x => new { x.TenantId, x.SaleId }).IsUnique();
        builder.HasIndex(x => new { x.TenantId, x.PainterId });
    }
}

public class CommissionRuleConfiguration : IEntityTypeConfiguration<CommissionRule>
{
    public void Configure(EntityTypeBuilder<CommissionRule> builder)
    {
        builder.ToTable("commission_rules", t => t.HasCheckConstraint("ck_commission_rules_rate", "\"RatePercent\" >= 0 AND \"RatePercent\" <= 50"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Basis).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.RatePercent).HasColumnType("decimal(5,2)");
        builder.Property(x => x.Note).HasMaxLength(200);
        builder.HasIndex(x => new { x.TenantId, x.Version }).IsUnique();
    }
}

public class CommissionEntryConfiguration : IEntityTypeConfiguration<CommissionEntry>
{
    public void Configure(EntityTypeBuilder<CommissionEntry> builder)
    {
        builder.ToTable("commission_entries");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.BaseAmount).HasColumnType("decimal(18,2)");
        builder.Property(x => x.Amount).HasColumnType("decimal(18,2)");
        builder.HasOne<Painter>().WithMany().HasForeignKey(x => x.PainterId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_commission_entries_painter");
        // Each fact is counted once.
        builder.HasIndex(x => new { x.TenantId, x.SaleId }).IsUnique().HasFilter("\"Kind\" = 'Earned'").HasDatabaseName("ux_commission_entries_earned");
        builder.HasIndex(x => new { x.TenantId, x.SaleId }).IsUnique().HasFilter("\"Kind\" = 'VoidAdjustment'").HasDatabaseName("ux_commission_entries_void");
        builder.HasIndex(x => new { x.TenantId, x.SaleReturnId }).IsUnique().HasFilter("\"Kind\" = 'ReturnAdjustment'").HasDatabaseName("ux_commission_entries_return");
        builder.HasIndex(x => new { x.TenantId, x.PayoutId }).IsUnique().HasFilter("\"Kind\" = 'Payout'").HasDatabaseName("ux_commission_entries_payout");
        builder.HasIndex(x => new { x.TenantId, x.PainterId, x.OccurredAt });
    }
}

public class CommissionPayoutConfiguration : IEntityTypeConfiguration<CommissionPayout>
{
    public void Configure(EntityTypeBuilder<CommissionPayout> builder)
    {
        builder.ToTable("commission_payouts", t => t.HasCheckConstraint("ck_commission_payouts_amount_positive", "\"Amount\" > 0"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Amount).HasColumnType("decimal(18,2)");
        builder.Property(x => x.PaymentMode).HasConversion<string>().HasMaxLength(50).IsRequired();
        builder.Property(x => x.Reference).HasMaxLength(60);
        builder.Property(x => x.Note).HasMaxLength(200);
        builder.Property(x => x.BusinessDate).HasColumnType("date");
        builder.HasOne<Painter>().WithMany().HasForeignKey(x => x.PainterId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_commission_payouts_painter");
        builder.HasIndex(x => new { x.TenantId, x.PainterId, x.PaidAt });
        builder.HasIndex(x => x.CashMovementId).IsUnique().HasFilter("\"CashMovementId\" IS NOT NULL");
    }
}
