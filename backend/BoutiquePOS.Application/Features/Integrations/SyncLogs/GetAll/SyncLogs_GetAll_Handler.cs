using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Integrations.SyncLogs.GetAll;

public class SyncLogs_GetAll_Handler : IRequestHandler<SyncLogs_GetAll_Query, List<SyncLogs_GetAll_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public SyncLogs_GetAll_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<List<SyncLogs_GetAll_Response>> Handle(SyncLogs_GetAll_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var query = _context.IntegrationSyncLogs
            .Include(l => l.IntegrationProvider)
            .Where(l => l.TenantId == tenantId);

        if (request.IntegrationProviderId.HasValue)
            query = query.Where(l => l.IntegrationProviderId == request.IntegrationProviderId.Value);
        if (request.SyncType.HasValue)
            query = query.Where(l => l.SyncType == request.SyncType.Value);
        if (request.Status.HasValue)
            query = query.Where(l => l.Status == request.Status.Value);

        return await query
            .OrderByDescending(l => l.StartedAt)
            .Select(l => new SyncLogs_GetAll_Response(
                l.Id, l.IntegrationProvider!.DisplayName, l.SyncType, l.Status,
                l.StartedAt, l.CompletedAt, l.ItemsProcessed, l.ItemsFailed, l.Summary))
            .ToListAsync(cancellationToken);
    }
}
