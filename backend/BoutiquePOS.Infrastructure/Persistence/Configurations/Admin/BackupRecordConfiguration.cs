using BoutiquePOS.Domain.Entities.Admin;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Admin;

// W5 slice 6: backup and restore-test evidence entered by the owner.
public class BackupRecordConfiguration : IEntityTypeConfiguration<BackupRecord>
{
    public void Configure(EntityTypeBuilder<BackupRecord> builder)
    {
        builder.ToTable("backup_records", t =>
        {
            t.HasCheckConstraint("ck_backup_records_kind", "\"Kind\" IN ('Backup', 'RestoreTest')");
            t.HasCheckConstraint("ck_backup_records_outcome", "\"Outcome\" IN ('Succeeded', 'Failed')");
        });
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Kind).IsRequired().HasMaxLength(20);
        builder.Property(e => e.Outcome).IsRequired().HasMaxLength(20);
        builder.Property(e => e.Method).IsRequired().HasMaxLength(120);
        builder.Property(e => e.Sha256).HasMaxLength(64);
        builder.Property(e => e.RestoredSha256).HasMaxLength(64);
        builder.Property(e => e.Notes).HasMaxLength(500);
        builder.HasIndex(e => new { e.TenantId, e.RanAt });
    }
}
