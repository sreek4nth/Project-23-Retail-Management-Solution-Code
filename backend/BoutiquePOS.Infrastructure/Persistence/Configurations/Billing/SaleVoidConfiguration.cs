using BoutiquePOS.Domain.Entities.Billing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Billing;

/// <summary>
/// C4 P0-5 (DEC-06 #7): one void per sale (unique SaleId); FKs Restrict so a
/// void record can never lose its sale, shift or approval token.
/// </summary>
public class SaleVoidConfiguration : IEntityTypeConfiguration<SaleVoid>
{
    public void Configure(EntityTypeBuilder<SaleVoid> builder)
    {
        builder.ToTable("sale_voids");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Reason).IsRequired().HasMaxLength(500);
        builder.Property(x => x.GrandTotal).HasColumnType("numeric(18,2)");
        builder.Property(x => x.CashReturned).HasColumnType("numeric(18,2)");
        builder.Property(x => x.NonCashReturned).HasColumnType("numeric(18,2)");
        builder.Property(x => x.CreditReversed).HasColumnType("numeric(18,2)");
        builder.Property(x => x.StoreCreditReissued).HasColumnType("numeric(18,2)");

        builder.HasOne(x => x.Sale)
            .WithMany()
            .HasForeignKey(x => x.SaleId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_sale_voids_sale");

        builder.HasOne<BoutiquePOS.Domain.Entities.Shifts.Shift>()
            .WithMany()
            .HasForeignKey(x => x.ShiftId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_sale_voids_shift");

        builder.HasOne<ApprovalToken>()
            .WithMany()
            .HasForeignKey(x => x.ApprovalTokenId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_sale_voids_approval_token");

        builder.HasIndex(x => x.SaleId).IsUnique().HasDatabaseName("ux_sale_voids_sale");
        builder.HasIndex(x => new { x.TenantId, x.VoidedAt });
        builder.HasIndex(x => new { x.TenantId, x.ShiftId });
    }
}
