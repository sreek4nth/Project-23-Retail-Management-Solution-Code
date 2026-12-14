using BoutiquePOS.Domain.Entities.Tax;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Tax;

public class HsnCodeConfiguration : IEntityTypeConfiguration<HsnCode>
{
    public void Configure(EntityTypeBuilder<HsnCode> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Code).IsRequired().HasMaxLength(10);
        builder.Property(e => e.Description).IsRequired().HasMaxLength(500);
        builder.Property(e => e.GstRatePercent).HasColumnType("numeric(5,2)");
        builder.HasIndex(e => new { e.TenantId, e.Code }).IsUnique();
        builder.ToTable("hsn_codes");
    }
}