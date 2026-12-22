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
        builder.Property(x => x.ExtractedText).HasColumnType("text");   // W3 slice 6
        builder.Property(x => x.TextSource).HasMaxLength(20);            // W3 slice 7
        builder.Property(x => x.LowConfidenceWords).HasColumnType("text");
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

// W3 slice 6: reading templates (versioned) and supplier item aliases.
public class SupplierDocumentTemplateConfiguration : IEntityTypeConfiguration<SupplierDocumentTemplate>
{
    public void Configure(EntityTypeBuilder<SupplierDocumentTemplate> builder)
    {
        builder.ToTable("supplier_document_templates");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).IsRequired().HasMaxLength(100);
        builder.Property(x => x.RulesJson).IsRequired().HasColumnType("text");
        builder.HasIndex(x => new { x.TenantId, x.FamilyId, x.Version }).IsUnique();
        // One newest version per family.
        builder.HasIndex(x => new { x.TenantId, x.FamilyId }).IsUnique().HasFilter("\"IsCurrent\"");
        builder.HasIndex(x => new { x.TenantId, x.SupplierId });
    }
}

public class SupplierItemAliasConfiguration : IEntityTypeConfiguration<SupplierItemAlias>
{
    public void Configure(EntityTypeBuilder<SupplierItemAlias> builder)
    {
        builder.ToTable("supplier_item_aliases");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.SupplierItemText).IsRequired().HasMaxLength(200);
        builder.Property(x => x.Source).IsRequired().HasMaxLength(20);
        builder.HasIndex(x => new { x.TenantId, x.SupplierId, x.SupplierItemText }).IsUnique();
    }
}

// W3 slice 9: optional provider settings (one row per business) and its usage log.
public class ExtractionProviderSettingConfiguration : IEntityTypeConfiguration<ExtractionProviderSetting>
{
    public void Configure(EntityTypeBuilder<ExtractionProviderSetting> builder)
    {
        builder.ToTable("extraction_provider_settings");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.AdapterCode).HasMaxLength(50);
        builder.Property(x => x.Model).HasMaxLength(100);
        builder.Property(x => x.CredentialReference).HasMaxLength(80);
        builder.Property(x => x.MonthlyCostLimit).HasColumnType("numeric(18,2)");
        builder.Property(x => x.EstimatedCostPerCall).HasColumnType("numeric(18,2)");
        builder.Property(x => x.AllowedSupplierIdsJson).IsRequired().HasColumnType("text");
        builder.Property(x => x.LastProbeFingerprint).HasMaxLength(240);
        builder.HasIndex(x => x.TenantId).IsUnique();
    }
}

public class ExtractionProviderUsageConfiguration : IEntityTypeConfiguration<ExtractionProviderUsage>
{
    public void Configure(EntityTypeBuilder<ExtractionProviderUsage> builder)
    {
        builder.ToTable("extraction_provider_usage");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.AdapterCode).IsRequired().HasMaxLength(50);
        builder.Property(x => x.Model).HasMaxLength(100);
        builder.Property(x => x.Kind).IsRequired().HasMaxLength(20);
        builder.Property(x => x.Outcome).IsRequired().HasMaxLength(20);
        builder.Property(x => x.EstimatedCost).HasColumnType("numeric(18,2)");
        builder.Property(x => x.Error).HasMaxLength(300);
        builder.HasIndex(x => new { x.TenantId, x.OccurredAt });
    }
}
