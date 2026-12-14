using BoutiquePOS.Domain.Entities.Customer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Customer;

public class StoreCreditAccountConfiguration : IEntityTypeConfiguration<Domain.Entities.Customer.StoreCreditAccount>
{
    public void Configure(EntityTypeBuilder<Domain.Entities.Customer.StoreCreditAccount> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.CurrentBalance)
               .HasColumnType("numeric(18,2)");

        builder.Property(e => e.RowVersion)
               .IsRequired();

        // One account per customer per tenant.
        builder.HasIndex(e => new { e.TenantId, e.CustomerId }).IsUnique();

        builder.HasOne(e => e.Customer)
               .WithMany()
               .HasForeignKey(e => e.CustomerId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable("store_credit_accounts");
    }
}