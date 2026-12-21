using BoutiquePOS.Domain.Entities.Supplier;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BoutiquePOS.Domain.Enums;
namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Supplier;

public class SupplierConfiguration : IEntityTypeConfiguration<BoutiquePOS.Domain.Entities.Supplier.Supplier>
{
    public void Configure(EntityTypeBuilder<BoutiquePOS.Domain.Entities.Supplier.Supplier> builder)
    {
        builder.ToTable("Suppliers");
        // W3 slice 4: purchase terms.
        builder.Property(x => x.CashDiscountPercent).HasPrecision(5, 2);

        builder.HasKey(s => s.Id);

        builder.Property(s => s.SupplierCode)
               .IsRequired()
               .HasMaxLength(50);

        builder.HasIndex(s => new { s.TenantId, s.SupplierCode })
               .IsUnique();

        builder.Property(s => s.Name)
               .IsRequired()
               .HasMaxLength(200);

        builder.Property(s => s.IsActive)
               .IsRequired()
               .HasDefaultValue(true);

        builder.Property(s => s.IsPreferred)
               .IsRequired()
               .HasDefaultValue(false);

        builder.Property(s => s.SupplierType)
       .IsRequired()
       .HasDefaultValue(SupplierType.General);

        builder.Property(s => s.Remarks)
               .HasMaxLength(1000);

        // One-to-one with SupplierContact
        builder.HasOne(s => s.Contact)
               .WithOne(c => c.Supplier)
               .HasForeignKey<SupplierContact>(c => c.SupplierId)
               .OnDelete(DeleteBehavior.Cascade);

        // One-to-many with StockEntry (nullable FK on StockEntry side)
        builder.HasMany(s => s.StockEntries)
               .WithOne(se => se.Supplier)
               .HasForeignKey(se => se.SupplierId)
               .OnDelete(DeleteBehavior.SetNull);
    }
}