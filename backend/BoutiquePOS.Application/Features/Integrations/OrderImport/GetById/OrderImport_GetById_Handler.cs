using BoutiquePOS.Application.Common.Exceptions;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Integrations.OrderImport.GetById;

public class OrderImport_GetById_Handler : IRequestHandler<OrderImport_GetById_Query, OrderImport_GetById_Response>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public OrderImport_GetById_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<OrderImport_GetById_Response> Handle(OrderImport_GetById_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var order = await _context.ExternalOrders
            .Include(o => o.IntegrationProvider)
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == request.ExternalOrderId && o.TenantId == tenantId, cancellationToken);

        if (order is null)
            throw new NotFoundException("External order not found.");

        return new OrderImport_GetById_Response(
            order.Id,
            order.ExternalOrderNumber,
            order.IntegrationProvider!.DisplayName,
            order.OrderedAt,
            order.CustomerName,
            order.CustomerPhone,
            order.TotalAmount,
            order.Currency,
            order.ImportStatus,
            order.PaymentReference,
            order.Items.Select(i => new OrderImport_GetById_LineItem(
                i.ExternalProductId, i.ExternalVariantId, i.ProductVariantId,
                i.ProductVariantId.HasValue, i.Quantity, i.UnitPrice, i.LineTotal)).ToList());
    }
}