using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Finance;

/// <summary>
/// W5 slice 0 (W4 review 5.4, GAP-W4-001; ADM-11, CTL-03): the static UPI QR picture a bank issued to a shop.
///
/// The owner uploads the picture for one shop; it belongs to that shop and its legal entity. It is shown to the
/// cashier next to the UPI ID and payee name it was uploaded for, only while the shop's UPI ID setting is still
/// that UPI ID. Showing it does not check any payment: a UPI amount stays "Recorded" until it is matched to the
/// statement (TenderCheck). Nothing here talks to a bank, a gateway or a provider.
/// A new upload or a removal keeps the old row (IsCurrent = false), so the history stays.
/// </summary>
public class UpiQrImage : TenantAwareEntity
{
    public Guid ShopId { get; set; }
    public Guid LegalEntityId { get; set; }
    public string ContentType { get; set; } = string.Empty;   // image/png or image/jpeg
    public byte[] Content { get; set; } = Array.Empty<byte>();
    public string Sha256 { get; set; } = string.Empty;
    public int Width { get; set; }
    public int Height { get; set; }
    public string PayeeVpa { get; set; } = string.Empty;      // the UPI ID the owner confirmed for this picture
    public string? PayeeName { get; set; }
    public Guid UploadedByUserId { get; set; }
    public DateTime UploadedAt { get; set; }
    public bool IsCurrent { get; set; } = true;
    public Guid? RemovedByUserId { get; set; }
    public DateTime? RemovedAt { get; set; }
    public string? RemovedReason { get; set; }
}
