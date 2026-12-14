using BoutiquePOS.Domain.Entities.Billing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Billing;

public class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.InvoiceNumber).IsRequired().HasMaxLength(50);
        builder.Property(e => e.GrandTotal).HasColumnType("numeric(18,2)");

        builder.HasOne(e => e.Sale)
               .WithOne(s => s.Invoice)
               .HasForeignKey<Invoice>(e => e.SaleId)
               .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(e => new { e.TenantId, e.InvoiceNumber }).IsUnique();

        builder.ToTable("invoices");
    }
}