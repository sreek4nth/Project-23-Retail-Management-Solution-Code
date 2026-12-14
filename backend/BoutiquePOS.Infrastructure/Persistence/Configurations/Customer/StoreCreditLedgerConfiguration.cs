using BoutiquePOS.Domain.Entities.Customer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Customer;

public class StoreCreditLedgerConfiguration : IEntityTypeConfiguration<Domain.Entities.Customer.StoreCreditLedger>
{
    public void Configure(EntityTypeBuilder<Domain.Entities.Customer.StoreCreditLedger> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.AmountDelta)
               .HasColumnType("numeric(18,2)");

        builder.Property(e => e.BalanceAfter)
               .HasColumnType("numeric(18,2)");

        builder.Property(e => e.ReferenceType)
               .IsRequired()
               .HasMaxLength(50);

        builder.Property(e => e.Notes)
               .HasMaxLength(500);

        builder.HasIndex(e => new { e.TenantId, e.CustomerId, e.PostedAt });
        builder.HasIndex(e => new { e.ReferenceType, e.ReferenceId });

        builder.HasOne(e => e.Customer)
               .WithMany()
               .HasForeignKey(e => e.CustomerId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable("store_credit_ledgers");
    }
}