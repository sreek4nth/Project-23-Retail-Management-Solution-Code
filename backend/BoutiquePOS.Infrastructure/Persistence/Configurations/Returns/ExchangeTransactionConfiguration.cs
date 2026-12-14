using BoutiquePOS.Domain.Entities.Returns;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Returns;

public class ExchangeTransactionConfiguration : IEntityTypeConfiguration<ExchangeTransaction>
{
    public void Configure(EntityTypeBuilder<ExchangeTransaction> entity)
    {
        entity.HasKey(e => e.Id);

        // C4 ADR 007 Section 4: int -> decimal(18,3) so fractional quantities
        // (metres of fabric) are not truncated.
        entity.Property(e => e.ReplacementQuantity).HasColumnType("numeric(18,3)");
        entity.Property(e => e.ReplacementUnitPrice).HasColumnType("numeric(18,2)");
        entity.Property(e => e.DifferenceAmount).HasColumnType("numeric(18,2)");
        entity.Property(e => e.ExchangeCreditApplied).HasColumnType("numeric(18,2)");

        entity.HasIndex(e => new { e.TenantId, e.SaleReturnId }).IsUnique();

        entity.HasOne(e => e.ReplacementProductVariant)
              .WithMany()
              .HasForeignKey(e => e.ReplacementProductVariantId)
              .OnDelete(DeleteBehavior.Restrict);

        // C4 ADR 007 — the replacement sale. Null for legacy (pre-ADR 007) rows.
        // Restrict delete: a sale that settled an exchange must not be deletable
        // out from under the exchange record.
        entity.HasOne(e => e.ReplacementSale)
              .WithMany()
              .HasForeignKey(e => e.ReplacementSaleId)
              .OnDelete(DeleteBehavior.Restrict);
    }
}
