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
        // W5 slice 3: one row per copy number of an invoice (old rows have none, and NULLs never clash).
        builder.Property(e => e.Reason).HasMaxLength(200);
        builder.HasIndex(e => new { e.TenantId, e.InvoiceId, e.CopyNumber }).IsUnique()
               .HasDatabaseName("ux_invoice_print_logs_copy");
        builder.ToTable("invoice_print_logs");
    }
}