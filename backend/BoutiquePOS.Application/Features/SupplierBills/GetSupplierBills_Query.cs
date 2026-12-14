using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.SupplierBills;

/// <summary>
/// C4 final run (09 Dec 2026, Part A / G-08): read-only list of a supplier's
/// bills with their lines, newest first. Without it a bill left Disputed (the
/// manager approval not completed on the post screen) could not be found or
/// resolved again in the UI. Tenant-scoped; returns the line ids the existing
/// issue-discrepancy-token / approve-discrepancy endpoints need. No writes.
/// </summary>
public class GetSupplierBills_Query : IRequest<Result<List<SupplierBillListItem>>>
{
    public Guid SupplierId { get; set; }
}

public class SupplierBillListItem
{
    public Guid SupplierBillId { get; set; }
    public string BillNumber { get; set; } = string.Empty;
    public DateOnly BillDate { get; set; }
    public string State { get; set; } = string.Empty;
    public decimal GrandTotal { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? PostedAt { get; set; }
    public List<SupplierBillListLine> Lines { get; set; } = new();
}

public class SupplierBillListLine
{
    public Guid SupplierBillLineItemId { get; set; }
    public int LineNumber { get; set; }
    public string Sku { get; set; } = string.Empty;
    public decimal BilledQuantity { get; set; }
    public decimal BilledUnitCost { get; set; }
    public decimal? MatchedQuantity { get; set; }
    public decimal? MatchedUnitCost { get; set; }
    public decimal? VarianceQuantity { get; set; }
    public decimal? VarianceUnitCost { get; set; }
    public decimal LineTotal { get; set; }
    public string MatchState { get; set; } = string.Empty;
}

public class GetSupplierBills_Handler
    : IRequestHandler<GetSupplierBills_Query, Result<List<SupplierBillListItem>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public GetSupplierBills_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db; _tenant = tenant;
    }

    public async Task<Result<List<SupplierBillListItem>>> Handle(
        GetSupplierBills_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var supplierExists = await _db.Suppliers
            .AnyAsync(s => s.Id == request.SupplierId && s.TenantId == tenantId, cancellationToken);
        if (!supplierExists)
            return Result<List<SupplierBillListItem>>.Failure("Supplier not found.");

        var bills = await _db.SupplierBills
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId && b.SupplierId == request.SupplierId)
            .OrderByDescending(b => b.CreatedAt)
            .Select(b => new SupplierBillListItem
            {
                SupplierBillId = b.Id,
                BillNumber = b.BillNumber,
                BillDate = b.BillDate,
                State = b.State.ToString(),
                GrandTotal = b.GrandTotal,
                CreatedAt = b.CreatedAt,
                PostedAt = b.PostedAt,
                Lines = b.Lines
                    .OrderBy(l => l.LineNumber)
                    .Select(l => new SupplierBillListLine
                    {
                        SupplierBillLineItemId = l.Id,
                        LineNumber = l.LineNumber,
                        Sku = _db.ProductVariants
                            .Where(v => v.Id == l.ProductVariantId)
                            .Select(v => v.Sku)
                            .FirstOrDefault() ?? string.Empty,
                        BilledQuantity = l.BilledQuantity,
                        BilledUnitCost = l.BilledUnitCost,
                        MatchedQuantity = l.MatchedQuantity,
                        MatchedUnitCost = l.MatchedUnitCost,
                        VarianceQuantity = l.VarianceQuantity,
                        VarianceUnitCost = l.VarianceUnitCost,
                        LineTotal = l.LineTotal,
                        MatchState = l.MatchState.ToString(),
                    })
                    .ToList(),
            })
            .ToListAsync(cancellationToken);

        return Result<List<SupplierBillListItem>>.Success(bills);
    }
}
