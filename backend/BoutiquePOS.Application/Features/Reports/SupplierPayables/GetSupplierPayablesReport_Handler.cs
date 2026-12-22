using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Reports.SupplierPayables;

public class GetSupplierPayablesReport_Handler
    : IRequestHandler<GetSupplierPayablesReport_Query, Result<SupplierPayablesReportResponse>>
{
    private readonly IAppDbContext  _db;
    private readonly ITenantContext _tenant;

    public GetSupplierPayablesReport_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db; _tenant = tenant;
    }

    public async Task<Result<SupplierPayablesReportResponse>> Handle(
        GetSupplierPayablesReport_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        var now = DateTime.UtcNow;

        var suppliers = await _db.Suppliers
            .Where(s => s.TenantId == tenantId)
            .Select(s => new { s.Id, s.SupplierCode, s.Name })
            .ToListAsync(cancellationToken);

        var ledger = await _db.SupplierLedgers
            .Where(l => l.TenantId == tenantId)
            .Select(l => new LedgerRow { SupplierId = l.SupplierId, Delta = l.AmountDelta, At = l.OccurredAt, EntityId = l.LegalEntityId })
            .ToListAsync(cancellationToken);

        // W4 slice 1: per-entity payable over all rows (each row once); then keep the chosen entity only.
        var entityNames = await _db.LegalEntities.AsNoTracking().Where(e => e.TenantId == tenantId)
            .ToDictionaryAsync(e => e.Id, e => e.Name, cancellationToken);
        var entityTotals = ledger.GroupBy(l => l.EntityId)
            .Select(g => new BoutiquePOS.Application.Features.Reports.CustomerBalances.EntityTotal
                { LegalEntityId = g.Key, Name = g.Key is Guid id && entityNames.TryGetValue(id, out var n) ? n : "(no entity)", Total = g.Sum(x => x.Delta) })
            .Where(t => t.Total != 0m).OrderBy(t => t.Name).ToList();
        if (request.LegalEntityId is Guid only)
            ledger = ledger.Where(l => l.EntityId == only).ToList();

        var receiptLines = await _db.GoodsReceiptLineItems
            .Where(g => g.TenantId == tenantId)
            .Select(g => new ReceiptRow
            {
                LineId = g.Id, SupplierId = g.GoodsReceipt.PurchaseOrder.SupplierId,
                Qty = g.ReceivedQuantity, Cost = g.ActualCostPrice,
            })
            .ToListAsync(cancellationToken);

        // C4 final run (E.7, G-10): a Disputed bill has no supplier-ledger row yet, so
        // its lines are not in the payable; counting its Matched lines as "billed"
        // made them vanish from both columns. Only bills that have posted count.
        var billedStates = new[] { SupplierBillState.Posted, SupplierBillState.PartiallyPaid,
            SupplierBillState.Paid };
        var matchedStates = new[] { SupplierBillLineMatchState.Matched, SupplierBillLineMatchState.DiscrepancyApproved };
        var billed = await _db.SupplierBillLineItems
            .Where(b => b.TenantId == tenantId && b.MatchedGoodsReceiptLineItemId != null
                     && billedStates.Contains(b.SupplierBill.State) && matchedStates.Contains(b.MatchState))
            .Select(b => new { LineId = b.MatchedGoodsReceiptLineItemId!.Value, Qty = b.MatchedQuantity ?? 0m })
            .ToListAsync(cancellationToken);
        var billedByLine = billed.GroupBy(b => b.LineId).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));

        // C4 final run (B.12, G-04): goods sent back by a posted purchase return are no
        // longer awaiting a bill. Without this, a return made before the bill left the
        // returned units in "unbilled" while the supplier ledger was already credited.
        var returnedByLine = (await _db.PurchaseReturnLineItems
                .Where(l => l.TenantId == tenantId && l.GoodsReceiptLineItemId != null
                         && l.PurchaseReturn.State == PurchaseReturnState.Posted)
                .Select(l => new { LineId = l.GoodsReceiptLineItemId!.Value, l.ReturnedQuantity })
                .ToListAsync(cancellationToken))
            .GroupBy(x => x.LineId).ToDictionary(g => g.Key, g => g.Sum(x => x.ReturnedQuantity));

        var rows = new List<SupplierPayableRow>();
        foreach (var s in suppliers)
        {
            var mine = ledger.Where(l => l.SupplierId == s.Id).OrderBy(l => l.At).ToList();
            var balance = mine.Sum(l => l.Delta);
            // Unbilled receipts are not split by entity; shown only in the consolidated view.
            var unbilled = request.LegalEntityId is not null ? 0m : receiptLines.Where(r => r.SupplierId == s.Id).Sum(r =>
            {
                billedByLine.TryGetValue(r.LineId, out var b);
                returnedByLine.TryGetValue(r.LineId, out var returned);
                var open = r.Qty - b - returned;
                return open > 0m ? open * r.Cost : 0m;
            });
            if (balance == 0m && unbilled == 0m) continue;

            var row = new SupplierPayableRow
            {
                SupplierId = s.Id, SupplierCode = s.SupplierCode, Name = s.Name,
                PayableBalance = balance, UnbilledReceiptValue = unbilled,
            };

            // FIFO: credits (negative deltas) settle the oldest charges first.
            var credits = -mine.Where(l => l.Delta < 0m).Sum(l => l.Delta);
            foreach (var charge in mine.Where(l => l.Delta > 0m))
            {
                var applied = Math.Min(charge.Delta, credits);
                credits -= applied;
                var open = charge.Delta - applied;
                if (open <= 0m) continue;
                var days = (int)(now - charge.At).TotalDays;
                if (days <= 30) row.Age0To30 += open;
                else if (days <= 60) row.Age31To60 += open;
                else if (days <= 90) row.Age61To90 += open;
                else row.Age90Plus += open;
            }
            rows.Add(row);
        }

        rows = rows.OrderByDescending(r => r.PayableBalance).ThenBy(r => r.Name).ToList();
        return Result<SupplierPayablesReportResponse>.Success(new SupplierPayablesReportResponse
        {
            AsOfUtc = now, Rows = rows,
            TotalPayable = rows.Sum(r => r.PayableBalance),
            TotalUnbilledReceiptValue = rows.Sum(r => r.UnbilledReceiptValue),
            LegalEntityId = request.LegalEntityId,
            Entities = entityTotals,
        });
    }

    private class LedgerRow
    {
        public Guid SupplierId { get; set; }
        public decimal Delta { get; set; }
        public DateTime At { get; set; }
        public Guid? EntityId { get; set; }
    }

    private class ReceiptRow
    {
        public Guid LineId { get; set; }
        public Guid SupplierId { get; set; }
        public decimal Qty { get; set; }
        public decimal Cost { get; set; }
    }
}