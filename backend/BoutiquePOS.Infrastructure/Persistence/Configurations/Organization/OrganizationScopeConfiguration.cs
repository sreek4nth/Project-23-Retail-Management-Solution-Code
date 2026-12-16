using BoutiquePOS.Domain.Entities.Organization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Organization;

// W1 NR-01: tables for legal entities, shops, godowns and counters.
// Codes are unique per tenant (shops) or per shop (godowns, counters).
// Class names end in "TableConfiguration" to avoid clashing with the C4 ShopConfiguration entity.
// Parents cannot be deleted while children exist (Restrict); records are deactivated, not deleted.

public class LegalEntityTableConfiguration : IEntityTypeConfiguration<LegalEntity>
{
    public void Configure(EntityTypeBuilder<LegalEntity> builder)
    {
        builder.ToTable("legal_entities");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TenantId).IsRequired();
        builder.Property(x => x.Name).IsRequired().HasMaxLength(150);
        builder.Property(x => x.Gstin).HasMaxLength(15);
        builder.HasIndex(x => new { x.TenantId, x.Name })
            .IsUnique()
            .HasDatabaseName("uq_legal_entities_tenant_name");
    }
}

public class ShopTableConfiguration : IEntityTypeConfiguration<Shop>
{
    public void Configure(EntityTypeBuilder<Shop> builder)
    {
        builder.ToTable("shops");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TenantId).IsRequired();
        builder.Property(x => x.Code).IsRequired().HasMaxLength(20);
        builder.Property(x => x.Name).IsRequired().HasMaxLength(150);
        builder.HasOne<LegalEntity>()
            .WithMany()
            .HasForeignKey(x => x.LegalEntityId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.TenantId, x.Code })
            .IsUnique()
            .HasDatabaseName("uq_shops_tenant_code");
    }
}

public class GodownTableConfiguration : IEntityTypeConfiguration<Godown>
{
    public void Configure(EntityTypeBuilder<Godown> builder)
    {
        builder.ToTable("godowns");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TenantId).IsRequired();
        builder.Property(x => x.Code).IsRequired().HasMaxLength(20);
        builder.Property(x => x.Name).IsRequired().HasMaxLength(150);
        builder.HasOne<Shop>()
            .WithMany()
            .HasForeignKey(x => x.ShopId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.ShopId, x.Code })
            .IsUnique()
            .HasDatabaseName("uq_godowns_shop_code");
    }
}

public class CounterTableConfiguration : IEntityTypeConfiguration<Counter>
{
    public void Configure(EntityTypeBuilder<Counter> builder)
    {
        builder.ToTable("counters");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TenantId).IsRequired();
        builder.Property(x => x.Code).IsRequired().HasMaxLength(20);
        builder.Property(x => x.Name).IsRequired().HasMaxLength(150);
        builder.HasOne<Shop>()
            .WithMany()
            .HasForeignKey(x => x.ShopId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.ShopId, x.Code })
            .IsUnique()
            .HasDatabaseName("uq_counters_shop_code");
    }
}

// W1 NR-02: per-shop access grants. Capability stored as int. Lookup index on (UserId, ShopId).
public class UserShopGrantTableConfiguration : IEntityTypeConfiguration<UserShopGrant>
{
    public void Configure(EntityTypeBuilder<UserShopGrant> builder)
    {
        builder.ToTable("user_shop_grants");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TenantId).IsRequired();
        builder.Property(x => x.Capability).HasConversion<int>().IsRequired();
        builder.HasOne<Shop>()
            .WithMany()
            .HasForeignKey(x => x.ShopId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.UserId, x.ShopId })
            .HasDatabaseName("ix_user_shop_grants_user_shop");
    }
}