using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.GoodsReceipts.GetAll;

public class GoodsReceipt_GetAll_Query : IRequest<Result<List<GoodsReceipt_GetAll_Response>>>
{
    public Guid PurchaseOrderId { get; set; }
}

public class GoodsReceipt_GetAll_Response
{
    public Guid GoodsReceiptId { get; set; }
    public string ReceiptNumber { get; set; } = string.Empty;
    public DateOnly ReceivedDate { get; set; }
    public string? Remarks { get; set; }
    public int LineItemCount { get; set; }
    public decimal TotalReceivedQuantity { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class GoodsReceipt_GetAll_Handler
    : IRequestHandler<GoodsReceipt_GetAll_Query, Result<List<GoodsReceipt_GetAll_Response>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public GoodsReceipt_GetAll_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db; _tenant = tenant;
    }

    public async Task<Result<List<GoodsReceipt_GetAll_Response>>> Handle(
        GoodsReceipt_GetAll_Query query, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var results = await _db.GoodsReceipts
            .Include(g => g.LineItems)
            .Where(g => g.PurchaseOrderId == query.PurchaseOrderId && g.TenantId == tenantId)
            .OrderByDescending(g => g.CreatedAt)
            .Select(g => new GoodsReceipt_GetAll_Response
            {
                GoodsReceiptId         = g.Id,
                ReceiptNumber          = g.ReceiptNumber,
                ReceivedDate           = g.ReceivedDate,
                Remarks                = g.Remarks,
                LineItemCount          = g.LineItems.Count,
                TotalReceivedQuantity  = g.LineItems.Sum(li => li.ReceivedQuantity),
                CreatedAt              = g.CreatedAt,
            })
            .ToListAsync(cancellationToken);

        return Result<List<GoodsReceipt_GetAll_Response>>.Success(results);
    }
}