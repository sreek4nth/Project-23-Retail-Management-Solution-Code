using BoutiquePOS.Domain.Entities.Integrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Integrations;

public class IntegrationProviderConfiguration : IEntityTypeConfiguration<IntegrationProvider>
{
    public void Configure(EntityTypeBuilder<IntegrationProvider> builder)
    {
        builder.ToTable("integration_providers");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.ProviderType).HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.ProviderType }).IsUnique();

        builder.HasMany(x => x.Credentials)
            .WithOne(x => x.IntegrationProvider)
            .HasForeignKey(x => x.IntegrationProviderId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(x => x.Mappings)
            .WithOne(x => x.IntegrationProvider)
            .HasForeignKey(x => x.IntegrationProviderId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
