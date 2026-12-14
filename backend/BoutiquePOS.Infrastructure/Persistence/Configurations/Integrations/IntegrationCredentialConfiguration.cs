using BoutiquePOS.Domain.Entities.Integrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Integrations;

public class IntegrationCredentialConfiguration : IEntityTypeConfiguration<IntegrationCredential>
{
    public void Configure(EntityTypeBuilder<IntegrationCredential> builder)
    {
        builder.ToTable("integration_credentials");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.CredentialKey).HasMaxLength(100).IsRequired();
        builder.Property(x => x.EncryptedValue).IsRequired();

        builder.HasIndex(x => new { x.IntegrationProviderId, x.CredentialKey }).IsUnique();
    }
}
