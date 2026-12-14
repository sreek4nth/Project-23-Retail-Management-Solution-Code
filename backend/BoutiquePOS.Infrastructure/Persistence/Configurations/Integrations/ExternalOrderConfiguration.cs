using BoutiquePOS.Domain.Entities.Integrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Integrations;

public class ExternalOrderConfiguration : IEntityTypeConfiguration<ExternalOrder>
{
    public void Configure(EntityTypeBuilder<ExternalOrder> builder)
    {
        builder.ToTable("external_orders");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.ExternalOrderId).HasMaxLength(100).IsRequired();
        builder.Property(x => x.ExternalOrderNumber).HasMaxLength(100).IsRequired();
        builder.Property(x => x.CustomerName).HasMaxLength(200);
        builder.Property(x => x.CustomerPhone).HasMaxLength(20);
        builder.Property(x => x.Currency).HasMaxLength(10).IsRequired();
        builder.Property(x => x.ImportStatus).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.PaymentReference).HasMaxLength(200);
        builder.Property(x => x.TotalAmount).HasColumnType("numeric(18,2)");
        builder.Property(x => x.RawPayloadSnapshot).HasColumnType("jsonb");

        // Prevents the same external order from ever being imported twice per provider.
        builder.HasIndex(x => new { x.IntegrationProviderId, x.ExternalOrderId }).IsUnique();

        builder.HasMany(x => x.Items)
            .WithOne(x => x.ExternalOrder)
            .HasForeignKey(x => x.ExternalOrderId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
