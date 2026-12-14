using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Billing;

/// <summary>
/// Payment header for a completed Sale. Created together with Sale, SaleItem,
/// and Invoice in CompleteSale_Handler's single atomic save (Module 3.7).
/// </summary>
public class Payment : TenantAwareEntity
{
    public Guid SaleId { get; set; }
    public decimal TotalAmount { get; set; }

    public Sale Sale { get; set; } = null!;
    public ICollection<PaymentSplit> Splits { get; set; } = new List<PaymentSplit>();
}