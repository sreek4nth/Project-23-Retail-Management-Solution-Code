using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Catalog;

public class Category : TenantAwareEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
}
