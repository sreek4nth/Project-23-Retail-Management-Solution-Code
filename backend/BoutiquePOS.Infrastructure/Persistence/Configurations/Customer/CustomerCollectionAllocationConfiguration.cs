using BoutiquePOS.Domain.Entities.Customer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Customer;

public class CustomerCollectionAllocationConfiguration : IEntityTypeConfiguration<Domain.Entities.Customer.CustomerCollectionAllocation>
{
    public void Configure(EntityTypeBuilder<Domain.Entities.Customer.CustomerCollectionAllocation> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.AppliedAmount)
               .HasColumnType("numeric(18,2)");

        builder.HasIndex(e => new { e.TenantId, e.CustomerCollectionId });
        builder.HasIndex(e => new { e.TenantId, e.CustomerLedgerId });

        builder.HasOne(e => e.CustomerCollection)
               .WithMany(c => c.Allocations)
               .HasForeignKey(e => e.CustomerCollectionId)
               .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(e => e.CustomerLedger)
               .WithMany()
               .HasForeignKey(e => e.CustomerLedgerId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable("customer_collection_allocations");
    }
}