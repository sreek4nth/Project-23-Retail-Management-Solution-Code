using BoutiquePOS.Domain.Entities.Integrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Integrations;

public class ExternalOrderItemConfiguration : IEntityTypeConfiguration<ExternalOrderItem>
{
    public void Configure(EntityTypeBuilder<ExternalOrderItem> builder)
    {
        builder.ToTable("external_order_items");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.ExternalProductId).HasMaxLength(100).IsRequired();
        builder.Property(x => x.ExternalVariantId).HasMaxLength(100).IsRequired();
        builder.Property(x => x.UnitPrice).HasColumnType("numeric(18,2)");
        builder.Property(x => x.LineTotal).HasColumnType("numeric(18,2)");
    }
}
