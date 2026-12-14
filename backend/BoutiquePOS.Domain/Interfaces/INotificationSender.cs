using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Interfaces;

// Foundation interface for Phase 10. WhatsAppNotificationSender is the only implementation
// and it stubs the actual send (queues + logs intent) — see Infrastructure/Integrations.
public interface INotificationSender
{
    NotificationChannel Channel { get; }

    Task<NotificationSendResult> SendAsync(
        string recipientPhone,
        NotificationTriggerType triggerType,
        string templatePayloadJson,
        CancellationToken cancellationToken = default);
}

public record NotificationSendResult(bool Success, string? ProviderMessageId, string? Error);
