using BoutiquePOS.Domain.Entities.Printing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Printing;

public class InvoicePrintLogConfiguration : IEntityTypeConfiguration<InvoicePrintLog>
{
    public void Configure(EntityTypeBuilder<InvoicePrintLog> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.PrintType).IsRequired().HasMaxLength(20);
        builder.Property(e => e.ReceiptFormat).IsRequired().HasMaxLength(20);
        builder.HasIndex(e => new { e.TenantId, e.InvoiceId });
        builder.ToTable("invoice_print_logs");
    }
}