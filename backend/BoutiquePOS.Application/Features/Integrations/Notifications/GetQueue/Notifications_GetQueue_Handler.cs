using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Integrations.Notifications.GetQueue;

public class Notifications_GetQueue_Handler : IRequestHandler<Notifications_GetQueue_Query, List<Notifications_GetQueue_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public Notifications_GetQueue_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<List<Notifications_GetQueue_Response>> Handle(Notifications_GetQueue_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var query = _context.NotificationQueue.Where(n => n.TenantId == tenantId);

        if (request.Status.HasValue)
            query = query.Where(n => n.Status == request.Status.Value);

        return await query
            .OrderByDescending(n => n.CreatedAt)
            .Select(n => new Notifications_GetQueue_Response(
                n.Id, n.Channel, n.TriggerType, n.RecipientPhone, n.Status,
                n.AttemptCount, n.LastAttemptAt, n.CreatedAt))
            .ToListAsync(cancellationToken);
    }
}
