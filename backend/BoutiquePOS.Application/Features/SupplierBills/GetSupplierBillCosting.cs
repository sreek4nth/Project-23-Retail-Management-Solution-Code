using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.SupplierBills;

// W3 slice 3 (NR-12, NR-17; check W3-01): the costing worksheet of one supplier bill - the cost
// parts as printed, the allocation frozen at posting with the rules used, and the payable check:
// landed values + GST left out of cost + remainder kept separate = bill total. Read only.
public class GetSupplierBillCosting_Query : IRequest<Result<SupplierBillCosting_Response>>
{
    public Guid SupplierBillId { get; set; }
}

public class SupplierBillCostingLine
{
    public int LineNumber { get; set; }
    public Guid ProductVariantId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public decimal BilledQuantity { get; set; }
    public decimal FreeQuantity { get; set; }
    public decimal BilledUnitCost { get; set; }
    public decimal LineSubTotal { get; set; }
    public decimal LineDiscountAmount { get; set; }
    public decimal LineTaxRatePercent { get; set; }
    public decimal LineTaxAmount { get; set; }
    public decimal LineTotal { get; set; }
    public decimal? AllocatedBillDiscount { get; set; }
    public decimal? AllocatedCharges { get; set; }
    public decimal? IncludedTax { get; set; }
    public decimal? AllocatedRemainder { get; set; }
    public decimal? LandedValue { get; set; }
    public decimal? LandedUnitCost { get; set; }
}

public class SupplierBillCosting_Response
{
    public Guid SupplierBillId { get; set; }
    public string BillNumber { get; set; } = string.Empty;
    public string SupplierName { get; set; } = string.Empty;
    public DateOnly BillDate { get; set; }
    public string State { get; set; } = string.Empty;
    public decimal SubTotal { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal BillDiscountAmount { get; set; }
    public decimal FreightAmount { get; set; }
    public decimal OtherChargesAmount { get; set; }
    public decimal RoundingAmount { get; set; }
    public decimal GrandTotal { get; set; }
    public string? CostingPolicy { get; set; }
    public string? CostingStatus { get; set; }
    public decimal? AllocationRemainder { get; set; }
    public bool IsAllocated { get; set; }
    /// <summary>Landed values + GST left out of cost + remainder kept separate (equals GrandTotal when allocated).</summary>
    public decimal? ReconciledTotal { get; set; }
    public decimal? Difference { get; set; }
    public List<SupplierBillCostingLine> Lines { get; set; } = new();
}

public class GetSupplierBillCosting_Handler : IRequestHandler<GetSupplierBillCosting_Query, Result<SupplierBillCosting_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public GetSupplierBillCosting_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db; _tenant = tenant;
    }

    public async Task<Result<SupplierBillCosting_Response>> Handle(GetSupplierBillCosting_Query query, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var bill = await _db.SupplierBills.AsNoTracking()
            .Include(b => b.Supplier)
            .Include(b => b.Lines)
            .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Id == query.SupplierBillId, ct);
        if (bill is null)
            return Result<SupplierBillCosting_Response>.Failure("Supplier bill not found.");

        var variantIds = bill.Lines.Select(l => l.ProductVariantId).Distinct().ToList();
        var variants = await _db.ProductVariants.AsNoTracking()
            .Where(v => v.TenantId == tenantId && variantIds.Contains(v.Id))
            .Select(v => new { v.Id, v.Sku, Name = v.Product.Name })
            .ToDictionaryAsync(v => v.Id, ct);

        var lines = bill.Lines.OrderBy(l => l.LineNumber).Select(l => new SupplierBillCostingLine
        {
            LineNumber = l.LineNumber,
            ProductVariantId = l.ProductVariantId,
            Sku = variants.GetValueOrDefault(l.ProductVariantId)?.Sku ?? string.Empty,
            ProductName = variants.GetValueOrDefault(l.ProductVariantId)?.Name ?? string.Empty,
            BilledQuantity = l.BilledQuantity,
            FreeQuantity = l.FreeQuantity,
            BilledUnitCost = l.BilledUnitCost,
            LineSubTotal = l.LineSubTotal,
            LineDiscountAmount = l.LineDiscountAmount,
            LineTaxRatePercent = l.LineTaxRate * 100m,
            LineTaxAmount = l.LineTaxAmount,
            LineTotal = l.LineTotal,
            AllocatedBillDiscount = l.AllocatedBillDiscount,
            AllocatedCharges = l.AllocatedCharges,
            IncludedTax = l.IncludedTax,
            AllocatedRemainder = l.AllocatedRemainder,
            LandedValue = l.LandedValue,
            LandedUnitCost = l.LandedUnitCost,
        }).ToList();

        var allocated = lines.Count > 0 && lines.All(l => l.LandedValue.HasValue);
        decimal? reconciled = allocated
            ? lines.Sum(l => l.LandedValue!.Value) + lines.Sum(l => l.LineTaxAmount - l.IncludedTax!.Value) + (bill.AllocationRemainder ?? 0m)
            : null;

        return Result<SupplierBillCosting_Response>.Success(new SupplierBillCosting_Response
        {
            SupplierBillId = bill.Id,
            BillNumber = bill.BillNumber,
            SupplierName = bill.Supplier.Name,
            BillDate = bill.BillDate,
            State = bill.State.ToString(),
            SubTotal = bill.SubTotal,
            TaxTotal = bill.TaxTotal,
            BillDiscountAmount = bill.BillDiscountAmount,
            FreightAmount = bill.FreightAmount,
            OtherChargesAmount = bill.OtherChargesAmount,
            RoundingAmount = bill.RoundingAmount,
            GrandTotal = bill.GrandTotal,
            CostingPolicy = bill.CostingPolicy,
            CostingStatus = bill.CostingStatus,
            AllocationRemainder = bill.AllocationRemainder,
            IsAllocated = allocated,
            ReconciledTotal = reconciled,
            Difference = reconciled is decimal r ? r - bill.GrandTotal : null,
            Lines = lines,
        });
    }
}
