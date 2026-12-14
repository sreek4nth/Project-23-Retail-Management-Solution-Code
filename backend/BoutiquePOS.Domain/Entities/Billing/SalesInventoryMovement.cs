using BoutiquePOS.Domain.Common;
namespace BoutiquePOS.Domain.Entities.Billing;
public class SalesInventoryMovement : TenantAwareEntity
{
    public Guid SaleId { get; set; }
    public Guid SaleItemId { get; set; }
    public Guid ProductVariantId { get; set; }
    public decimal QuantityDeducted { get; set; }
    public Guid InventoryLedgerId { get; set; }
}
