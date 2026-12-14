using BoutiquePOS.Domain.Entities.Tax;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Tax;

public class ProductTaxMappingConfiguration : IEntityTypeConfiguration<ProductTaxMapping>
{
    public void Configure(EntityTypeBuilder<ProductTaxMapping> builder)
    {
        builder.HasKey(e => e.Id);
        builder.HasOne(e => e.HsnCode).WithMany(h => h.ProductTaxMappings)
               .HasForeignKey(e => e.HsnCodeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(e => e.ProductVariant).WithMany()
               .HasForeignKey(e => e.ProductVariantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.TenantId, e.ProductVariantId }).IsUnique();
        builder.ToTable("product_tax_mappings");
    }
}