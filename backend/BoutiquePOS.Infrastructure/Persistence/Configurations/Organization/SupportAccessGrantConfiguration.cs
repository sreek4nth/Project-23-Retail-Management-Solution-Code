using BoutiquePOS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Organization;

// W1 slice 8b: support grants, read per account and time.
public class SupportAccessGrantConfiguration : IEntityTypeConfiguration<SupportAccessGrant>
{
    public void Configure(EntityTypeBuilder<SupportAccessGrant> builder)
    {
        builder.ToTable("support_access_grants", t =>
            t.HasCheckConstraint("ck_support_access_grants_period", "\"EndsAt\" > \"StartsAt\""));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TenantId).IsRequired();
        builder.Property(x => x.Reason).IsRequired().HasMaxLength(300);
        builder.HasIndex(x => new { x.TenantId, x.UserId, x.EndsAt })
            .HasDatabaseName("ix_support_access_grants_user_end");
        builder.HasOne<BoutiquePOS.Domain.Entities.User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
