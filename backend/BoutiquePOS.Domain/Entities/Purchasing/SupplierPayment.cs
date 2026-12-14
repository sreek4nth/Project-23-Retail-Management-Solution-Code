using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Purchasing;

public class SupplierPayment : TenantAwareEntity
{
    public Guid SupplierId { get; set; }
    public DateOnly PaymentDate { get; set; }
    public decimal Amount { get; set; }
    public PaymentMode PaymentMode { get; set; }
    public string? Reference { get; set; }
    public string? Remarks { get; set; }
    public DateTime PostedAt { get; set; } = DateTime.UtcNow;
    public Guid PostedByUserId { get; set; }

    // C4 P0-6: the posting user's open shift. Required for Cash payments (paid
    // out of that drawer); stamped when available otherwise. Null for pre-P0-6 rows.
    public Guid? ShiftId { get; set; }

    public Supplier.Supplier Supplier { get; set; } = null!;
}
