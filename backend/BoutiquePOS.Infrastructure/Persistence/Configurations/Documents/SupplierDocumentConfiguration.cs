using BoutiquePOS.Domain.Entities.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Documents;

// W3 slice 5: supplier documents taken in for review.
public class SupplierDocumentConfiguration : IEntityTypeConfiguration<SupplierDocument>
{
    public void Configure(EntityTypeBuilder<SupplierDocument> builder)
    {
        builder.ToTable("supplier_documents");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.FileName).IsRequired().HasMaxLength(200);
        builder.Property(x => x.ContentType).IsRequired().HasMaxLength(50);
        builder.Property(x => x.Sha256).IsRequired().HasMaxLength(64);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.ExtractionMethod).IsRequired().HasMaxLength(20);
        builder.Property(x => x.DraftJson).IsRequired().HasColumnType("text");
        builder.Property(x => x.RejectedReason).HasMaxLength(300);
        // The same file (same bytes) is taken in once per business.
        builder.HasIndex(x => new { x.TenantId, x.Sha256 }).IsUnique();
        builder.HasIndex(x => new { x.TenantId, x.Status, x.CreatedAt });
    }
}

public class SupplierDocumentFileConfiguration : IEntityTypeConfiguration<SupplierDocumentFile>
{
    public void Configure(EntityTypeBuilder<SupplierDocumentFile> builder)
    {
        builder.ToTable("supplier_document_files");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Content).IsRequired().HasColumnType("bytea");
        builder.HasIndex(x => new { x.TenantId, x.SupplierDocumentId }).IsUnique();
    }
}

public class SupplierDocumentEventConfiguration : IEntityTypeConfiguration<SupplierDocumentEvent>
{
    public void Configure(EntityTypeBuilder<SupplierDocumentEvent> builder)
    {
        builder.ToTable("supplier_document_events");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Event).IsRequired().HasMaxLength(40);
        builder.Property(x => x.Message).HasMaxLength(500);
        builder.HasIndex(x => new { x.TenantId, x.SupplierDocumentId, x.OccurredAt });
    }
}
