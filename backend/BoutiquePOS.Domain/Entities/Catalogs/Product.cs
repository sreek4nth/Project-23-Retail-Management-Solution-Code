using BoutiquePOS.Domain.Common;
namespace BoutiquePOS.Domain.Entities.Catalog;
public class Product : TenantAwareEntity
{
    public string Name { get; set; } = string.Empty;
    public string ProductCode { get; set; } = string.Empty;
    public Guid CategoryId { get; set; }
    public Guid? BrandId { get; set; }
    public string? Description { get; set; }
    public string? HsnCode { get; set; }
    public decimal GstRate { get; set; } = 0m;
    public bool IsTaxInclusive { get; set; } = false;
    public bool IsActive { get; set; } = true;
    public Category Category { get; set; } = null!;
    public Brand? Brand { get; set; }
    public ICollection<ProductVariant> Variants { get; set; } = new List<ProductVariant>();
}
