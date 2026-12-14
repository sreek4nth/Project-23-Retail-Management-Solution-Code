using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.PurchaseOrders.GetAll;

public class PurchaseOrder_GetAll_Query : IRequest<Result<List<PurchaseOrder_GetAll_Response>>>
{
    public Guid? SupplierId { get; set; }
    public PurchaseOrderStatus? Status { get; set; }
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
}

public class PurchaseOrder_GetAll_Response
{
    public Guid PurchaseOrderId { get; set; }
    public string PoNumber { get; set; } = string.Empty;
    public Guid SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public PurchaseOrderStatus Status { get; set; }
    public DateOnly OrderDate { get; set; }
    public DateOnly? ExpectedDeliveryDate { get; set; }
    public decimal TotalExpectedCost { get; set; }
    public int LineItemCount { get; set; }
}

public class PurchaseOrder_GetAll_Handler
    : IRequestHandler<PurchaseOrder_GetAll_Query, Result<List<PurchaseOrder_GetAll_Response>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public PurchaseOrder_GetAll_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db; _tenant = tenant;
    }

    public async Task<Result<List<PurchaseOrder_GetAll_Response>>> Handle(
        PurchaseOrder_GetAll_Query query, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var q = _db.PurchaseOrders
            .Include(p => p.Supplier)
            .Include(p => p.LineItems)
            .Where(p => p.TenantId == tenantId);

        if (query.SupplierId.HasValue)
            q = q.Where(p => p.SupplierId == query.SupplierId.Value);

        if (query.Status.HasValue)
            q = q.Where(p => p.Status == query.Status.Value);

        if (query.FromDate.HasValue)
            q = q.Where(p => p.OrderDate >= query.FromDate.Value);

        if (query.ToDate.HasValue)
            q = q.Where(p => p.OrderDate <= query.ToDate.Value);

        var results = await q
            .OrderByDescending(p => p.CreatedAt)
            .Select(p => new PurchaseOrder_GetAll_Response
            {
                PurchaseOrderId      = p.Id,
                PoNumber             = p.PoNumber,
                SupplierId           = p.SupplierId,
                SupplierName         = p.Supplier.Name,
                Status               = p.Status,
                OrderDate            = p.OrderDate,
                ExpectedDeliveryDate = p.ExpectedDeliveryDate,
                TotalExpectedCost    = p.TotalExpectedCost,
                LineItemCount        = p.LineItems.Count,
            })
            .ToListAsync(cancellationToken);

        return Result<List<PurchaseOrder_GetAll_Response>>.Success(results);
    }
}
