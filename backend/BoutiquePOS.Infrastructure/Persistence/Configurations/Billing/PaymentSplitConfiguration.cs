using BoutiquePOS.Domain.Entities.Billing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Billing;

public class PaymentSplitConfiguration : IEntityTypeConfiguration<PaymentSplit>
{
    public void Configure(EntityTypeBuilder<PaymentSplit> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.Amount).HasColumnType("numeric(18,2)");
        builder.Property(e => e.ReferenceNumber).HasMaxLength(100);
        // C3 DEC-04: tender accounting columns
        builder.Property(e => e.CashReceived).HasColumnType("numeric(18,2)");
        builder.Property(e => e.CashApplied).HasColumnType("numeric(18,2)");
        builder.Property(e => e.ChangeGiven).HasColumnType("numeric(18,2)");
        builder.Property(e => e.Operator).HasMaxLength(100);

        // C4 ADR 007 — optional link from an ExchangeCredit split to the
        // SaleReturn it settles. Restrict delete: a return with settled
        // exchange-credit splits must not be deletable out from under them.
        builder.HasOne(e => e.ExchangeSaleReturn)
               .WithMany()
               .HasForeignKey(e => e.ExchangeSaleReturnId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable("payment_splits");
    }
}
