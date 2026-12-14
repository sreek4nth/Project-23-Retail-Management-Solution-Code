using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Integrations;

// Foundation only: rows are enqueued on trigger events (invoice created, order imported)
// but INotificationSender implementations in Phase 10 stub the actual send — this table
// gives Phase 11+ a ready extension point plus visibility today via the monitoring UI.
public class NotificationQueue : TenantAwareEntity
{
    public NotificationChannel Channel { get; set; }
    public NotificationTriggerType TriggerType { get; set; }

    public string RecipientPhone { get; set; } = string.Empty;

    // JSON payload describing what would be sent (invoice number, amount, order ref, etc.)
    public string TemplatePayload { get; set; } = string.Empty;

    public NotificationStatus Status { get; set; } = NotificationStatus.Pending;
    public int AttemptCount { get; set; }
    public DateTime? LastAttemptAt { get; set; }
}
