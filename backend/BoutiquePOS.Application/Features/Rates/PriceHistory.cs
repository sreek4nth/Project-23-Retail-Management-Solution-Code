using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Rates;

// W1 slice 7b (NR-07): what an item was really sold and bought at, read from saved records only.
// Sold: posted sale lines (voided sales left out). Bought: goods receipt lines and stock entries.
// Read only; no migration. Opening history from an old system is not imported yet (gap register).
// Prices are as saved on each line; quantities are in the item's base unit.

public class SoldPriceDto
{
    public DateOnly Date { get; set; }
    public string? InvoiceNumber { get; set; }
    public Guid? CustomerId { get; set; }
    public string CustomerName { get; set; } = "Walk-in";
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineDiscountAmount { get; set; }
    public bool TaxInclusive { get; set; }
}

public class BoughtPriceDto
{
    public DateOnly Date { get; set; }
    public string Source { get; set; } = string.Empty; // "Goods receipt" or "Stock entry"
    public string? Reference { get; set; }           // receipt number or entry reference
    public Guid? SupplierId { get; set; }
    public string? SupplierName { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
}

public class PriceHistoryDto
{
    public List<SoldPriceDto> Sold { get; set; } = new();
    public List<BoughtPriceDto> Bought { get; set; } = new();
}

public class PriceHistory_Query : IRequest<Result<PriceHistoryDto>>
{
    public Guid ProductId { get; set; }
    public Guid VariantId { get; set; }
    public Guid? CustomerId { get; set; }  // only sales to this customer
    public Guid? SupplierId { get; set; }  // only purchases from this supplier
    public int Take { get; set; } = 50;
}

public class PriceHistory_Handler : IRequestHandler<PriceHistory_Query, Result<PriceHistoryDto>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public PriceHistory_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<Result<PriceHistoryDto>> Handle(PriceHistory_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        if (!await VariantRateRules.VariantExistsAsync(_db, tenantId, request.ProductId, request.VariantId, ct))
            return Result<PriceHistoryDto>.Failure("Variant not found.", "NOT_FOUND");
        var take = Math.Clamp(request.Take, 1, 200);

        var sold = await _db.SaleItems.AsNoTracking()
            .Where(i => i.ProductVariantId == request.VariantId && i.TenantId == tenantId && i.Sale.VoidedAt == null)
            .Where(i => request.CustomerId == null || i.Sale.CustomerId == request.CustomerId)
            .OrderByDescending(i => i.Sale.CreatedAt)
            .Take(take)
            .Select(i => new
            {
                i.Sale.CreatedAt,
                InvoiceDate = i.Sale.Invoice == null ? (DateOnly?)null : i.Sale.Invoice.InvoiceDate,
                InvoiceNumber = i.Sale.Invoice == null ? null : i.Sale.Invoice.InvoiceNumber,
                i.Sale.CustomerId,
                SnapshotName = i.Sale.Invoice == null ? null : i.Sale.Invoice.CustomerNameSnapshot,
                CustomerName = i.Sale.Customer == null ? null : i.Sale.Customer.Name,
                i.Quantity, i.UnitPrice, i.LineDiscountAmount, i.TaxInclusiveSnapshot,
            })
            .ToListAsync(ct);

        var received = await _db.GoodsReceiptLineItems.AsNoTracking()
            .Where(l => l.PurchaseOrderLineItem.ProductVariantId == request.VariantId && l.TenantId == tenantId)
            .Where(l => request.SupplierId == null || l.GoodsReceipt.PurchaseOrder.SupplierId == request.SupplierId)
            .OrderByDescending(l => l.GoodsReceipt.ReceivedDate).ThenByDescending(l => l.CreatedAt)
            .Take(take)
            .Select(l => new BoughtPriceDto
            {
                Date = l.GoodsReceipt.ReceivedDate, Source = "Goods receipt", Reference = l.GoodsReceipt.ReceiptNumber,
                SupplierId = l.GoodsReceipt.PurchaseOrder.SupplierId, SupplierName = l.GoodsReceipt.PurchaseOrder.Supplier.Name,
                Quantity = l.ReceivedQuantity, UnitCost = l.ActualCostPrice,
            })
            .ToListAsync(ct);

        var entered = await _db.StockEntries.AsNoTracking()
            .Where(e => e.ProductVariantId == request.VariantId && e.TenantId == tenantId)
            .Where(e => request.SupplierId == null || e.SupplierId == request.SupplierId)
            .OrderByDescending(e => e.EntryDate).ThenByDescending(e => e.CreatedAt)
            .Take(take)
            .Select(e => new BoughtPriceDto
            {
                Date = e.EntryDate, Source = "Stock entry", Reference = e.ReferenceNumber,
                SupplierId = e.SupplierId, SupplierName = e.Supplier == null ? null : e.Supplier.Name,
                Quantity = e.Quantity, UnitCost = e.CostPrice,
            })
            .ToListAsync(ct);

        return Result<PriceHistoryDto>.Success(new PriceHistoryDto
        {
            Sold = sold.Select(s => new SoldPriceDto
            {
                Date = s.InvoiceDate ?? DateOnly.FromDateTime(s.CreatedAt),
                InvoiceNumber = s.InvoiceNumber,
                CustomerId = s.CustomerId,
                CustomerName = s.SnapshotName ?? s.CustomerName ?? "Walk-in",
                Quantity = s.Quantity, UnitPrice = s.UnitPrice, LineDiscountAmount = s.LineDiscountAmount, TaxInclusive = s.TaxInclusiveSnapshot,
            }).ToList(),
            Bought = received.Concat(entered).OrderByDescending(b => b.Date).Take(take).ToList(),
        });
    }
}
