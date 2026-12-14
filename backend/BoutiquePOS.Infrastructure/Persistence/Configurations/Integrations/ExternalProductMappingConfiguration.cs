using BoutiquePOS.Domain.Entities.Integrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Integrations;

public class ExternalProductMappingConfiguration : IEntityTypeConfiguration<ExternalProductMapping>
{
    public void Configure(EntityTypeBuilder<ExternalProductMapping> builder)
    {
        builder.ToTable("external_product_mappings");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.ExternalProductId).HasMaxLength(100).IsRequired();
        builder.Property(x => x.ExternalVariantId).HasMaxLength(100).IsRequired();
        builder.Property(x => x.ExternalSku).HasMaxLength(100).IsRequired();
        builder.Property(x => x.SyncStatus).HasConversion<string>().HasMaxLength(20).IsRequired();

        // One BoutiquePOS variant maps to at most one external record per provider.
        builder.HasIndex(x => new { x.IntegrationProviderId, x.ProductVariantId }).IsUnique();
        builder.HasIndex(x => new { x.IntegrationProviderId, x.ExternalVariantId }).IsUnique();
    }
}
