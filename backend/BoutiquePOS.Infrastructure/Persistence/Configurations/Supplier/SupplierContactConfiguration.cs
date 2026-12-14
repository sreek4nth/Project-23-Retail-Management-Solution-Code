using BoutiquePOS.Domain.Entities.Supplier;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Supplier;

public class SupplierContactConfiguration : IEntityTypeConfiguration<SupplierContact>
{
    public void Configure(EntityTypeBuilder<SupplierContact> builder)
    {
        builder.ToTable("SupplierContacts");

        builder.HasKey(c => c.Id);

        builder.Property(c => c.ContactPersonName)
               .HasMaxLength(200);

        builder.Property(c => c.Phone)
               .HasMaxLength(20);

        builder.Property(c => c.Email)
               .HasMaxLength(200);

        builder.Property(c => c.Gstin)
               .HasMaxLength(15);

        builder.Property(c => c.AddressLine1)
               .HasMaxLength(300);

        builder.Property(c => c.City)
               .HasMaxLength(100);

        builder.Property(c => c.State)
               .HasMaxLength(100);

        builder.Property(c => c.Pincode)
               .HasMaxLength(10);

        builder.Property(c => c.PaymentTerms)
               .IsRequired(false);
    }
}