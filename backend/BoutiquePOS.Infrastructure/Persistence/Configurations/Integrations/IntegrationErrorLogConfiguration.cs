using BoutiquePOS.Domain.Entities.Integrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Integrations;

public class IntegrationErrorLogConfiguration : IEntityTypeConfiguration<IntegrationErrorLog>
{
    public void Configure(EntityTypeBuilder<IntegrationErrorLog> builder)
    {
        builder.ToTable("integration_error_logs");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.ErrorCode).HasMaxLength(100).IsRequired();
        builder.Property(x => x.ErrorMessage).HasMaxLength(2000).IsRequired();
        builder.Property(x => x.EntityReference).HasMaxLength(200);

        builder.HasIndex(x => new { x.TenantId, x.IsRetryable, x.ResolvedAt });
    }
}
