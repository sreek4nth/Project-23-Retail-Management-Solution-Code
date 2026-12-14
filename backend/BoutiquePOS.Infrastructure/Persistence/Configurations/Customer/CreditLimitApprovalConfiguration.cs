using BoutiquePOS.Domain.Entities.Customer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BoutiquePOS.Infrastructure.Persistence.Configurations.Customer;

public class CreditLimitApprovalConfiguration : IEntityTypeConfiguration<Domain.Entities.Customer.CreditLimitApproval>
{
    public void Configure(EntityTypeBuilder<Domain.Entities.Customer.CreditLimitApproval> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.RequestedAmount)
               .HasColumnType("numeric(18,2)");

        builder.Property(e => e.ApprovedAmount)
               .HasColumnType("numeric(18,2)");

        builder.Property(e => e.State)
               .HasConversion<int>();

        builder.Property(e => e.RejectionReason)
               .HasMaxLength(500);

        // Query patterns: pending queue, per-customer history, expiry sweep.
        builder.HasIndex(e => new { e.TenantId, e.CustomerId, e.State });
        builder.HasIndex(e => new { e.TenantId, e.State, e.ExpiresAt });

        builder.HasOne(e => e.Customer)
               .WithMany()
               .HasForeignKey(e => e.CustomerId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.ApprovalToken)
               .WithMany()
               .HasForeignKey(e => e.ApprovalTokenId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable("credit_limit_approvals");
    }
}