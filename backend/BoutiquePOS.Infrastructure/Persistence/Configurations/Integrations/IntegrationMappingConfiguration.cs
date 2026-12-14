using BoutiquePOS.Domain.Entities.Integrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Integrations;

public class IntegrationMappingConfiguration : IEntityTypeConfiguration<IntegrationMapping>
{
    public void Configure(EntityTypeBuilder<IntegrationMapping> builder)
    {
        builder.ToTable("integration_mappings");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.MappingType).HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(x => x.LocalKey).HasMaxLength(200).IsRequired();
        builder.Property(x => x.RemoteKey).HasMaxLength(200).IsRequired();

        builder.HasIndex(x => new { x.IntegrationProviderId, x.MappingType, x.LocalKey }).IsUnique();
    }
}
