using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.SupplierBills;

public class PostSupplierBill_Handler
    : IRequestHandler<PostSupplierBill_Command, Result<PostSupplierBill_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public PostSupplierBill_Handler(
        IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<PostSupplierBill_Response>> Handle(
        PostSupplierBill_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var supplier = await _db.Suppliers
            .FirstOrDefaultAsync(s => s.Id == request.SupplierId && s.TenantId == tenantId, cancellationToken);
        if (supplier is null)
            return Result<PostSupplierBill_Response>.Failure("Supplier not found.");

        var duplicate = await _db.SupplierBills.AnyAsync(
            b => b.TenantId == tenantId && b.SupplierId == request.SupplierId
                 && b.BillNumber == request.BillNumber && b.State != SupplierBillState.Voided,
            cancellationToken);
        if (duplicate)
            return Result<PostSupplierBill_Response>.Failure(
                $"A bill with number '{request.BillNumber}' already exists for this supplier.");

        var bill = new SupplierBill
        {
            TenantId = tenantId,
            SupplierId = request.SupplierId,
            PurchaseOrderId = request.PurchaseOrderId,
            BillNumber = request.BillNumber.Trim(),
            BillDate = request.BillDate,
            ReceivedDate = DateTime.UtcNow,
            State = SupplierBillState.Draft,
            Remarks = request.Remarks?.Trim(),
            CreatedAt = DateTime.UtcNow,
        };

        var responseLines = new List<PostSupplierBill_LineResult>();
        var anyDiscrepancy = false;
        decimal subTotal = 0m, taxTotal = 0m;

        var tx = _db.Database.CurrentTransaction is null
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;

        try
        {
            foreach (var input in request.Lines.OrderBy(l => l.LineNumber))
            {
                var lineSubTotal = Math.Round(input.BilledQuantity * input.BilledUnitCost, 2, MidpointRounding.AwayFromZero);
                subTotal += lineSubTotal;
                taxTotal += input.LineTaxAmount;

                var billLine = new SupplierBillLineItem
                {
                    TenantId = tenantId,
                    SupplierBillId = bill.Id,
                    LineNumber = input.LineNumber,
                    ProductVariantId = input.ProductVariantId,
                    BilledQuantity = input.BilledQuantity,
                    BilledUnitCost = input.BilledUnitCost,
                    LineSubTotal = lineSubTotal,
                    LineTaxRate = input.LineTaxRate,
                    LineTaxAmount = input.LineTaxAmount,
                    LineTotal = lineSubTotal + input.LineTaxAmount,
                    MatchState = SupplierBillLineMatchState.Unmatched,
                    CreatedAt = DateTime.UtcNow,
                };

                if (input.MatchedGoodsReceiptLineItemId.HasValue)
                {
                    var grLineId = input.MatchedGoodsReceiptLineItemId.Value;

                    var grLine = await _db.GoodsReceiptLineItems
                        .FromSqlRaw("SELECT * FROM goods_receipt_line_items WHERE \"Id\" = {0} FOR UPDATE", grLineId)
                        .IgnoreQueryFilters()
                        .Include(g => g.PurchaseOrderLineItem)
                        .FirstOrDefaultAsync(cancellationToken);

                    if (grLine is null)
                        return Result<PostSupplierBill_Response>.Failure(
                            $"Goods receipt line {grLineId} not found.");

                    if (grLine.PurchaseOrderLineItem.ProductVariantId != input.ProductVariantId)
                        return Result<PostSupplierBill_Response>.Failure(
                            $"Goods receipt line {grLineId} does not match the bill line's product variant.");

                    var alreadyBilled = await _db.SupplierBillLineItems
                        .Where(l => l.MatchedGoodsReceiptLineItemId == grLineId
                                    && l.SupplierBill.State != SupplierBillState.Voided)
                        .SumAsync(l => (decimal?)l.BilledQuantity, cancellationToken) ?? 0m;

                    if (alreadyBilled + input.BilledQuantity > grLine.ReceivedQuantity)
                        return Result<PostSupplierBill_Response>.Failure(
                            $"Billed quantity ({input.BilledQuantity}) plus already-billed ({alreadyBilled}) " +
                            $"exceeds received quantity ({grLine.ReceivedQuantity}).");

                    var varQty = grLine.ReceivedQuantity - input.BilledQuantity;
                    var varCost = grLine.ActualCostPrice - input.BilledUnitCost;

                    billLine.MatchedGoodsReceiptLineItemId = grLineId;
                    billLine.MatchedQuantity = grLine.ReceivedQuantity;
                    billLine.MatchedUnitCost = grLine.ActualCostPrice;
                    billLine.VarianceQuantity = varQty;
                    billLine.VarianceUnitCost = varCost;

                    if (varQty == 0m && varCost == 0m)
                    {
                        billLine.MatchState = SupplierBillLineMatchState.Matched;
                    }
                    else
                    {
                        billLine.MatchState = SupplierBillLineMatchState.DiscrepancyPendingApproval;
                        anyDiscrepancy = true;
                    }
                }
                else
                {
                    billLine.MatchState = SupplierBillLineMatchState.Matched;
                }

                bill.Lines.Add(billLine);
                _db.SupplierBillLineItems.Add(billLine);

                responseLines.Add(new PostSupplierBill_LineResult
                {
                    SupplierBillLineItemId = billLine.Id,
                    LineNumber = input.LineNumber,
                    MatchState = billLine.MatchState.ToString(),
                    MatchedQuantity = billLine.MatchedQuantity,
                    MatchedUnitCost = billLine.MatchedUnitCost,
                    VarianceQuantity = billLine.VarianceQuantity,
                    VarianceUnitCost = billLine.VarianceUnitCost,
                });
            }

            bill.SubTotal = subTotal;
            bill.TaxTotal = taxTotal;
            bill.GrandTotal = subTotal + taxTotal;

            if (anyDiscrepancy)
            {
                bill.State = SupplierBillState.Disputed;
            }
            else
            {
                bill.State = SupplierBillState.Posted;
                bill.PostedAt = DateTime.UtcNow;
                bill.PostedByUserId = _user.UserId;

                _db.SupplierLedgers.Add(new SupplierLedger
                {
                    TenantId = tenantId,
                    SupplierId = bill.SupplierId,
                    MovementType = SupplierLedgerMovementType.BillPosted,
                    ReferenceId = bill.Id,
                    AmountDelta = bill.GrandTotal,
                    BalanceAfter = 0m,
                    Reason = $"Supplier bill {bill.BillNumber} posted",
                    CreatedByUserId = _user.UserId,
                    OccurredAt = DateTime.UtcNow,
                    CreatedAt = DateTime.UtcNow,
                });
            }

            _db.SupplierBills.Add(bill);
            await _db.SaveChangesAsync(cancellationToken);

            if (tx is not null) await tx.CommitAsync(cancellationToken);
        }
        catch
        {
            if (tx is not null) await tx.RollbackAsync(cancellationToken);
            throw;
        }

        return Result<PostSupplierBill_Response>.Success(new PostSupplierBill_Response
        {
            SupplierBillId = bill.Id,
            BillNumber = bill.BillNumber,
            State = bill.State.ToString(),
            GrandTotal = bill.GrandTotal,
            Lines = responseLines,
        });
    }
}