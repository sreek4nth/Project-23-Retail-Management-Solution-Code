using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Application.Features.Integrations.Notifications.GetQueue;

public record Notifications_GetQueue_Response(
    Guid NotificationQueueId,
    NotificationChannel Channel,
    NotificationTriggerType TriggerType,
    string RecipientPhone,
    NotificationStatus Status,
    int AttemptCount,
    DateTime? LastAttemptAt,
    DateTime CreatedAt
);
