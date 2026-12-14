using BoutiquePOS.Domain.Entities.Integrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Integrations;

public class IntegrationSyncLogConfiguration : IEntityTypeConfiguration<IntegrationSyncLog>
{
    public void Configure(EntityTypeBuilder<IntegrationSyncLog> builder)
    {
        builder.ToTable("integration_sync_logs");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.SyncType).HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.Summary).HasMaxLength(2000);

        builder.HasIndex(x => new { x.TenantId, x.IntegrationProviderId, x.SyncType, x.StartedAt });

        builder.HasMany(x => x.Errors)
            .WithOne(x => x.IntegrationSyncLog)
            .HasForeignKey(x => x.IntegrationSyncLogId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
