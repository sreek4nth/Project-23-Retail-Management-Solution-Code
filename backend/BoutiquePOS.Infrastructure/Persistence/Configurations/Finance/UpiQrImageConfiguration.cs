using BoutiquePOS.Domain.Entities.Finance;
using BoutiquePOS.Domain.Entities.Organization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Finance;

// W5 slice 0 (W4 review 5.4): one current static UPI QR picture per shop; old ones kept.
public class UpiQrImageConfiguration : IEntityTypeConfiguration<UpiQrImage>
{
    public void Configure(EntityTypeBuilder<UpiQrImage> builder)
    {
        builder.ToTable("upi_qr_images", t => t.HasCheckConstraint("ck_upi_qr_images_size", "octet_length(\"Content\") BETWEEN 1 AND 307200"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.ContentType).HasMaxLength(20).IsRequired();
        builder.Property(x => x.Content).IsRequired();
        builder.Property(x => x.Sha256).HasMaxLength(64).IsRequired();
        builder.Property(x => x.PayeeVpa).HasMaxLength(100).IsRequired();
        builder.Property(x => x.PayeeName).HasMaxLength(100);
        builder.Property(x => x.RemovedReason).HasMaxLength(200);
        builder.HasOne<Shop>().WithMany().HasForeignKey(x => x.ShopId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_upi_qr_images_shop");
        builder.HasIndex(x => new { x.TenantId, x.ShopId }).IsUnique().HasFilter("\"IsCurrent\"").HasDatabaseName("ux_upi_qr_images_current");
    }
}
