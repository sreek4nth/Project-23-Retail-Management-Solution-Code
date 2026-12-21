using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Operations;

// W2 slice 7 (check W2-08; OPS-01..06, OPS-12): one row per keyed posting request (sale, return,
// exchange, purchase return, supplier payment). It is written outside the posting transaction:
// "Pending" before the posting runs, then "Posted" or "Failed" with a safe error code and message.
// If the server or the connection stops, the row stays Pending. The posting itself is proved by
// posted_operations (written inside the posting transaction), never by this row alone.
public enum OperationAttemptStatus
{
    Pending,
    Posted,
    Failed,
}

public class OperationAttempt : TenantAwareEntity
{
    public string OperationKey { get; set; } = string.Empty;
    public string OperationType { get; set; } = string.Empty;
    public OperationAttemptStatus Status { get; set; }
    public string? CorrelationId { get; set; }
    public Guid UserId { get; set; }
    public Guid? ShopId { get; set; }
    public Guid? CounterId { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime LastAttemptAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public int AttemptCount { get; set; }
    public int? HttpStatus { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
}
