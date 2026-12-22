using BoutiquePOS.Domain.Entities.Customer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Customer;

public class CustomerLedgerConfiguration : IEntityTypeConfiguration<Domain.Entities.Customer.CustomerLedger>
{
    public void Configure(EntityTypeBuilder<Domain.Entities.Customer.CustomerLedger> builder)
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

        builder.Property(e => e.State)
               .HasConversion<int>();

        // Query patterns: per-customer ledger reads and per-reference lookups.
        builder.HasIndex(e => new { e.TenantId, e.CustomerId, e.PostedAt });
        builder.HasIndex(e => new { e.TenantId, e.LegalEntityId, e.CustomerId });   // W4 slice 1: per-entity books
        builder.HasIndex(e => new { e.ReferenceType, e.ReferenceId });

        builder.HasOne(e => e.Customer)
               .WithMany()
               .HasForeignKey(e => e.CustomerId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable("customer_ledgers");
    }
}