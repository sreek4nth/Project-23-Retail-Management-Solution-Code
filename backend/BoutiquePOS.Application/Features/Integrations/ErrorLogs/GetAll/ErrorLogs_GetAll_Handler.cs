using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Integrations.ErrorLogs.GetAll;

public class ErrorLogs_GetAll_Handler : IRequestHandler<ErrorLogs_GetAll_Query, List<ErrorLogs_GetAll_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public ErrorLogs_GetAll_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<List<ErrorLogs_GetAll_Response>> Handle(ErrorLogs_GetAll_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var query = _context.IntegrationErrorLogs
            .Include(e => e.IntegrationProvider)
            .Where(e => e.TenantId == tenantId);

        if (request.IntegrationProviderId.HasValue)
            query = query.Where(e => e.IntegrationProviderId == request.IntegrationProviderId.Value);
        if (request.IsRetryable.HasValue)
            query = query.Where(e => e.IsRetryable == request.IsRetryable.Value);
        if (!request.IncludeResolved)
            query = query.Where(e => e.ResolvedAt == null);

        return await query
            .OrderByDescending(e => e.CreatedAt)
            .Select(e => new ErrorLogs_GetAll_Response(
                e.Id, e.IntegrationSyncLogId, e.IntegrationProvider!.DisplayName,
                e.ErrorCode, e.ErrorMessage, e.EntityReference, e.IsRetryable,
                e.RetryCount, e.ResolvedAt, e.CreatedAt))
            .ToListAsync(cancellationToken);
    }
}
