using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Application.Features.Suppliers.Create;

public class Supplier_Create_Response
{
    public Guid SupplierId { get; set; }
    public string SupplierCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public bool IsPreferred { get; set; }
    public SupplierType SupplierType { get; set; }
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
}