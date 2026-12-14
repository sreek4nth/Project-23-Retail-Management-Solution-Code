using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Billing;

/// <summary>
/// C1 (ADR-002, proposed): one row per successfully posted operation that carried a
/// client operation key. The row is written inside the posting transaction, so it
/// exists only if the posting committed. Same key + same fingerprint returns the
/// stored response; same key + different fingerprint is a conflict.
/// </summary>
public class PostedOperation : TenantAwareEntity
{
    public string OperationKey { get; set; } = string.Empty;
    public string OperationType { get; set; } = string.Empty;
    public string RequestFingerprint { get; set; } = string.Empty;
    public string ResponseJson { get; set; } = string.Empty;
}