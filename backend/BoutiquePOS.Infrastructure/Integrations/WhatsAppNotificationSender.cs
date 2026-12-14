using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.Extensions.Logging;

namespace BoutiquePOS.Infrastructure.Integrations;

// Phase 10 scope is "notification hook foundation" (Phase Document 10.7) — this sender
// does not call the real WhatsApp Business API. It exists so NotificationQueue rows have
// a concrete handler to run through end-to-end (queued -> "sent" -> logged), proving the
// extension point works, without building the live messaging integration itself.
public class WhatsAppNotificationSender : INotificationSender
{
    private readonly ILogger<WhatsAppNotificationSender> _logger;

    public WhatsAppNotificationSender(ILogger<WhatsAppNotificationSender> logger)
    {
        _logger = logger;
    }

    public NotificationChannel Channel => NotificationChannel.WhatsApp;

    public Task<NotificationSendResult> SendAsync(
        string recipientPhone,
        NotificationTriggerType triggerType,
        string templatePayloadJson,
        CancellationToken cancellationToken = default)
    {
        // Foundation stub: logs intent instead of calling the WhatsApp Business API.
        // Wiring a real provider (e.g. Meta Cloud API, Twilio) is future-phase scope.
        _logger.LogInformation(
            "[WhatsApp hook - foundation] Would send {TriggerType} notification to {Phone}. Payload: {Payload}",
            triggerType, recipientPhone, templatePayloadJson);

        return Task.FromResult(new NotificationSendResult(
            Success: true,
            ProviderMessageId: null,
            Error: null));
    }
}
