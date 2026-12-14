using BoutiquePOS.Domain.Entities.Billing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Billing;

public class InvoiceSeriesConfiguration : IEntityTypeConfiguration<InvoiceSeries>
{
    public void Configure(EntityTypeBuilder<InvoiceSeries> builder)
    {
        builder.ToTable("invoice_series");
        
        builder.HasKey(e => e.Id);
        
        builder.Property(e => e.FinancialYear).IsRequired().HasMaxLength(10);
        builder.Property(e => e.SeriesCode).IsRequired().HasMaxLength(20);
        builder.Property(e => e.Prefix).IsRequired().HasMaxLength(20);
        builder.Property(e => e.DeviceId).HasMaxLength(50);
        
        builder.HasIndex(e => new { e.TenantId, e.StoreId, e.FinancialYear, e.SeriesCode }).IsUnique();
    }
}
