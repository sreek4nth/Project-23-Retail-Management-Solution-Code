using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Integrations.OrderImport.GetAll;

public class OrderImport_GetAll_Handler : IRequestHandler<OrderImport_GetAll_Query, List<OrderImport_GetAll_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public OrderImport_GetAll_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<List<OrderImport_GetAll_Response>> Handle(OrderImport_GetAll_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var query = _context.ExternalOrders
            .Include(o => o.IntegrationProvider)
            .Include(o => o.Items)
            .Where(o => o.TenantId == tenantId);

        if (request.IntegrationProviderId.HasValue)
            query = query.Where(o => o.IntegrationProviderId == request.IntegrationProviderId.Value);

        if (request.Status.HasValue)
            query = query.Where(o => o.ImportStatus == request.Status.Value);

        return await query
            .OrderByDescending(o => o.OrderedAt)
            .Select(o => new OrderImport_GetAll_Response(
                o.Id,
                o.ExternalOrderNumber,
                o.IntegrationProvider!.DisplayName,
                o.OrderedAt,
                o.CustomerName,
                o.TotalAmount,
                o.Currency,
                o.ImportStatus,
                o.PaymentReference,
                o.Items.Count))
            .ToListAsync(cancellationToken);
    }
}
