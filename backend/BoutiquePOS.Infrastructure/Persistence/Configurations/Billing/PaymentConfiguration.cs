using BoutiquePOS.Domain.Entities.Billing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Billing;

public class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.TotalAmount).HasColumnType("numeric(18,2)");

        builder.HasOne(e => e.Sale)
               .WithOne(s => s.Payment)
               .HasForeignKey<Payment>(e => e.SaleId)
               .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(e => e.Splits)
               .WithOne(s => s.Payment)
               .HasForeignKey(s => s.PaymentId)
               .OnDelete(DeleteBehavior.Cascade);

        builder.ToTable("payments");
    }
}