using BoutiquePOS.Domain.Entities.Customer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Customer;

public class CustomerConfiguration : IEntityTypeConfiguration<Domain.Entities.Customer.Customer>
{
    public void Configure(EntityTypeBuilder<Domain.Entities.Customer.Customer> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.Name)
               .IsRequired()
               .HasMaxLength(200);

        builder.Property(e => e.MobileNumber)
               .IsRequired()
               .HasMaxLength(20);

        builder.Property(e => e.Email)
               .HasMaxLength(200);

        builder.Property(e => e.Address)
               .HasMaxLength(500);

        builder.HasIndex(e => new { e.TenantId, e.MobileNumber });
        builder.HasIndex(e => new { e.TenantId, e.Name });

        builder.ToTable("customers");
    }
}
