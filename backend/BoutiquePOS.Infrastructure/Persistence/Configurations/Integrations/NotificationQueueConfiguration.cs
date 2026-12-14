using BoutiquePOS.Domain.Entities.Integrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Integrations;

public class NotificationQueueConfiguration : IEntityTypeConfiguration<NotificationQueue>
{
    public void Configure(EntityTypeBuilder<NotificationQueue> builder)
    {
        builder.ToTable("notification_queue");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Channel).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.TriggerType).HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(x => x.RecipientPhone).HasMaxLength(20).IsRequired();
        builder.Property(x => x.TemplatePayload).HasColumnType("jsonb");
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.Status });
    }
}
