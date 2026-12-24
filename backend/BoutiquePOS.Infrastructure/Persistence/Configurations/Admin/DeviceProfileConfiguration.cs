using BoutiquePOS.Domain.Entities.Admin;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Admin;

// W5.1-2a: scanner and printer profiles of a counter, shop or the whole business.
public class DeviceProfileConfiguration : IEntityTypeConfiguration<DeviceProfile>
{
    public void Configure(EntityTypeBuilder<DeviceProfile> builder)
    {
        builder.ToTable("device_profiles", t =>
        {
            t.HasCheckConstraint("ck_device_profiles_kind", "\"Kind\" IN ('Scanner', 'Printer')");
            t.HasCheckConstraint("ck_device_profiles_terminator", "\"ScannerTerminator\" IS NULL OR \"ScannerTerminator\" IN ('Enter', 'Tab')");
            t.HasCheckConstraint("ck_device_profiles_window", "\"DuplicateWindowMs\" BETWEEN 0 AND 1000");
            t.HasCheckConstraint("ck_device_profiles_test", "\"LastTestOutcome\" IS NULL OR \"LastTestOutcome\" IN ('Passed', 'Failed')");
        });
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Kind).IsRequired().HasMaxLength(20);
        builder.Property(e => e.Alias).IsRequired().HasMaxLength(80);
        builder.Property(e => e.Model).IsRequired().HasMaxLength(120);
        builder.Property(e => e.Connection).IsRequired().HasMaxLength(60);
        builder.Property(e => e.DriverNotes).HasMaxLength(500);
        builder.Property(e => e.BrowserOs).HasMaxLength(120);
        builder.Property(e => e.ScannerPrefix).HasMaxLength(10);
        builder.Property(e => e.ScannerSuffix).HasMaxLength(10);
        builder.Property(e => e.ScannerTerminator).HasMaxLength(10);
        builder.Property(e => e.PaperLayout).HasMaxLength(60);
        builder.Property(e => e.LastTestOutcome).HasMaxLength(20);
        builder.Property(e => e.LastTestNote).HasMaxLength(300);
        builder.Property(e => e.Version).IsConcurrencyToken();
        builder.HasIndex(e => new { e.TenantId, e.Kind, e.ShopId, e.CounterId });
    }
}
