using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Organization;

// W1 NR-01: organisation scope below the group (Tenant).
//   Tenant (group) -> LegalEntity (GST/legal entity) -> Shop -> Godown / Counter
// No fixed shop count. Cross-entity transactions are excluded until DEC-01.

/// <summary>Legal / GST entity that issues invoices. Belongs to one group (tenant).</summary>
public class LegalEntity : TenantAwareEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Gstin { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Retail shop (branch). Posts under exactly one legal entity.</summary>
public class Shop : TenantAwareEntity
{
    public Guid LegalEntityId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
}

/// <summary>Stock-holding location of a shop.</summary>
public class Godown : TenantAwareEntity
{
    public Guid ShopId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
}

/// <summary>Billing point of a shop.</summary>
public class Counter : TenantAwareEntity
{
    public Guid ShopId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
}