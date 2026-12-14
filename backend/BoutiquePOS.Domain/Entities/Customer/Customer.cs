using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Customer;

/// <summary>
/// A retail customer profile belonging to a single tenant.
/// Created in Phase 4 — Customer Management.
/// CustomerId is optionally linked to Sales after Phase 4 migration.
/// </summary>
public class Customer : TenantAwareEntity
{
    public string Name { get; set; } = string.Empty;
    public string MobileNumber { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Address { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<BoutiquePOS.Domain.Entities.Billing.Sale> Sales { get; set; } = new List<BoutiquePOS.Domain.Entities.Billing.Sale>();
}
