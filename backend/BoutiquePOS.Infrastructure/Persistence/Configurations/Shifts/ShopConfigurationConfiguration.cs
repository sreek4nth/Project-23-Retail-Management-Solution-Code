using BoutiquePOS.Domain.Entities.Shifts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Shifts;

/// <summary>
/// C4 Phase E: EF Core configuration for ShopConfiguration (ADR 005 D9, 3.1, 3.4).
/// One row per tenant. TimeSpan maps to SQL "time" for the cutoff.
/// </summary>
public class ShopConfigurationConfiguration : IEntityTypeConfiguration<ShopConfiguration>
{
    public void Configure(EntityTypeBuilder<ShopConfiguration> builder)
    {
        builder.ToTable("shop_configurations");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.TenantId).IsRequired();

        builder.Property(x => x.BusinessDayCutoffLocal)
            .IsRequired()
            .HasColumnType("time")
            .HasDefaultValue(new TimeSpan(4, 0, 0));

        builder.Property(x => x.TimezoneId)
            .IsRequired()
            .HasMaxLength(64)
            .HasDefaultValue("Asia/Kolkata");

        builder.Property(x => x.CashierCashVarianceLimit)
            .IsRequired()
            .HasColumnType("decimal(18,2)")
            .HasDefaultValue(100.00m);

        builder.Property(x => x.CashierReturnApprovalLimit)
            .IsRequired()
            .HasColumnType("decimal(18,2)")
            .HasDefaultValue(1000.00m);

        // C4 P0-6: the shop's single store, pinned by the first OpenShift.
        builder.Property(x => x.StoreId);

        builder.HasIndex(x => x.TenantId)
            .IsUnique()
            .HasDatabaseName("uq_shop_configurations_tenant");
    }
}