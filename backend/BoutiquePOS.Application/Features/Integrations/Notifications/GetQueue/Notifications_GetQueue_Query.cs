using BoutiquePOS.Domain.Enums;
using MediatR;

namespace BoutiquePOS.Application.Features.Integrations.Notifications.GetQueue;

public record Notifications_GetQueue_Query(NotificationStatus? Status) : IRequest<List<Notifications_GetQueue_Response>>;
