namespace BoutiquePOS.Domain.Common;

public abstract class TenantAwareEntity : BaseEntity
{
    public Guid TenantId { get; set; }
}