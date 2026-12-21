using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Purchasing;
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

    public const string OperationTypeName = "PostSupplierBill";   // W3 slice 2
    public const string KeyConflictCode = "operation_key_conflict";

    public async Task<Result<PostSupplierBill_Response>> Handle(
        PostSupplierBill_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var key = request.OperationKey?.Trim();
        if (key is { Length: > 64 })
            return Result<PostSupplierBill_Response>.Failure("The Idempotency-Key can be up to 64 characters.");

        // W3 slice 3: cost parts are checked here too (direct handler calls skip the validator).
        static bool Money(decimal v) => v >= 0m && decimal.Round(v, 2) == v;
        if (!Money(request.BillDiscountAmount) || !Money(request.FreightAmount) || !Money(request.OtherChargesAmount)
            || request.RoundingAmount < -1m || request.RoundingAmount > 1m || decimal.Round(request.RoundingAmount, 2) != request.RoundingAmount)
            return Result<PostSupplierBill_Response>.Failure("Discount, freight and other charges must be zero or more and rounding between -1.00 and 1.00 (2 decimals).");
        if (request.Lines.Any(l => l.FreeQuantity < 0m || !Money(l.LineDiscountAmount)
                                   || l.LineDiscountAmount > Math.Round(l.BilledQuantity * l.BilledUnitCost, 2, MidpointRounding.AwayFromZero)))
            return Result<PostSupplierBill_Response>.Failure("Free quantity must be zero or more, and a line discount cannot be more than the line value.");

        var supplier = await _db.Suppliers
            .FirstOrDefaultAsync(s => s.Id == request.SupplierId && s.TenantId == tenantId, cancellationToken);
        if (supplier is null)
            return Result<PostSupplierBill_Response>.Failure("Supplier not found.");

        // W3 slice 2: the whole posting is one transaction. With a key, a retry replays the stored
        // result. The supplier row is locked, so two postings of the same bill number for one supplier
        // wait for each other and the second sees the first (never two payables for one bill).
        await using var tx = _db.Database.CurrentTransaction is null
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;

        if (!string.IsNullOrEmpty(key))
        {
            var fingerprint = Fingerprint(request);
            var claimed = await _db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO posted_operations (""Id"", ""CreatedAt"", ""TenantId"", ""OperationKey"", ""OperationType"", ""RequestFingerprint"", ""ResponseJson"")
                VALUES ({Guid.NewGuid()}, {DateTime.UtcNow}, {tenantId}, {key}, {OperationTypeName}, {fingerprint}, {string.Empty})
                ON CONFLICT (""TenantId"", ""OperationKey"") DO NOTHING", cancellationToken);
            if (claimed == 0)
            {
                var existing = await _db.PostedOperations.AsNoTracking()
                    .Where(o => o.TenantId == tenantId && o.OperationKey == key)
                    .Select(o => new { o.OperationType, o.RequestFingerprint, o.ResponseJson })
                    .FirstAsync(cancellationToken);
                if (existing.OperationType != OperationTypeName || existing.RequestFingerprint != fingerprint)
                    return Result<PostSupplierBill_Response>.Failure("This Idempotency-Key was already used with a different request.", KeyConflictCode);
                var replay = JsonSerializer.Deserialize<PostSupplierBill_Response>(existing.ResponseJson)
                    ?? throw new InvalidOperationException("Stored supplier bill result could not be read.");
                replay.IsReplay = true;
                return Result<PostSupplierBill_Response>.Success(replay);
            }
        }

        await _db.Database.ExecuteSqlInterpolatedAsync($@"
            SELECT 1 FROM ""Suppliers"" WHERE ""TenantId"" = {tenantId} AND ""Id"" = {request.SupplierId} FOR UPDATE", cancellationToken);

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
            BillDiscountAmount = request.BillDiscountAmount,
            FreightAmount = request.FreightAmount,
            OtherChargesAmount = request.OtherChargesAmount,
            RoundingAmount = request.RoundingAmount,
            CreatedAt = DateTime.UtcNow,
        };

        var responseLines = new List<PostSupplierBill_LineResult>();
        var anyDiscrepancy = false;
        decimal subTotal = 0m, taxTotal = 0m;

        try
        {
            foreach (var input in request.Lines.OrderBy(l => l.LineNumber))
            {
                var lineSubTotal = Math.Round(input.BilledQuantity * input.BilledUnitCost, 2, MidpointRounding.AwayFromZero);
                // W3 slice 3: sub-total is after line discounts (before tax and bill-level parts).
                subTotal += lineSubTotal - input.LineDiscountAmount;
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
                    LineTotal = lineSubTotal - input.LineDiscountAmount + input.LineTaxAmount,
                    FreeQuantity = input.FreeQuantity,
                    LineDiscountAmount = input.LineDiscountAmount,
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

                    // W3 slice 3: free units on the bill must match the free units received.
                    if (varQty == 0m && varCost == 0m && input.FreeQuantity == grLine.FreeQuantity)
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
            // W3 slice 3: lines (value - line discount + tax) - bill discount + freight + other + rounding.
            bill.GrandTotal = PurchaseCosting.GrandTotal(bill, bill.Lines);
            if (bill.GrandTotal < 0m)
                return Result<PostSupplierBill_Response>.Failure("The bill total cannot be below zero.");

            if (anyDiscrepancy)
            {
                bill.State = SupplierBillState.Disputed;
            }
            else
            {
                bill.State = SupplierBillState.Posted;
                bill.PostedAt = DateTime.UtcNow;
                bill.PostedByUserId = _user.UserId;
                // W3 slice 3: landed-cost allocation, once, frozen with the rules used.
                PurchaseCosting.Allocate(bill, bill.Lines.OrderBy(l => l.LineNumber).ToList(),
                    await PurchaseCostingPolicy.ReadAsync(_db, tenantId, cancellationToken));
                // W3 slice 4: supplier terms frozen on the bill.
                await SupplierTerms.FreezeAsync(_db, bill, cancellationToken);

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
        }
        catch
        {
            if (tx is not null) await tx.RollbackAsync(cancellationToken);
            throw;
        }

        var response = new PostSupplierBill_Response
        {
            SupplierBillId = bill.Id,
            BillNumber = bill.BillNumber,
            State = bill.State.ToString(),
            GrandTotal = bill.GrandTotal,
            CostingStatus = bill.CostingStatus,
            Lines = responseLines,
        };
        if (!string.IsNullOrEmpty(key))
            await _db.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE posted_operations SET ""ResponseJson"" = {JsonSerializer.Serialize(response)}, ""UpdatedAt"" = {DateTime.UtcNow}
                WHERE ""TenantId"" = {tenantId} AND ""OperationKey"" = {key}", cancellationToken);
        if (tx is not null) await tx.CommitAsync(cancellationToken);

        return Result<PostSupplierBill_Response>.Success(response);
    }

    private static string Fingerprint(PostSupplierBill_Command r)
    {
        var sb = new StringBuilder();
        sb.Append(r.SupplierId.ToString("D")).Append('|').Append(r.PurchaseOrderId?.ToString("D") ?? "-").Append('|')
          .Append(JsonSerializer.Serialize(r.BillNumber.Trim())).Append('|')
          .Append(r.BillDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|');
        foreach (var l in r.Lines.OrderBy(l => l.LineNumber))
            sb.Append(l.LineNumber).Append(':').Append(l.ProductVariantId.ToString("D")).Append('=')
              .Append(l.BilledQuantity.ToString("0.####", CultureInfo.InvariantCulture)).Append('@')
              .Append(l.BilledUnitCost.ToString("0.####", CultureInfo.InvariantCulture)).Append('t')
              .Append(l.LineTaxRate.ToString("0.####", CultureInfo.InvariantCulture)).Append('/')
              .Append(l.LineTaxAmount.ToString("0.####", CultureInfo.InvariantCulture)).Append('g')
              .Append(l.MatchedGoodsReceiptLineItemId?.ToString("D") ?? "-").Append('f')
              .Append(l.FreeQuantity.ToString("0.###", CultureInfo.InvariantCulture)).Append('d')
              .Append(l.LineDiscountAmount.ToString("0.##", CultureInfo.InvariantCulture)).Append('|');
        sb.Append("parts=").Append(r.BillDiscountAmount.ToString("0.##", CultureInfo.InvariantCulture)).Append('/')
          .Append(r.FreightAmount.ToString("0.##", CultureInfo.InvariantCulture)).Append('/')
          .Append(r.OtherChargesAmount.ToString("0.##", CultureInfo.InvariantCulture)).Append('/')
          .Append(r.RoundingAmount.ToString("0.##", CultureInfo.InvariantCulture)).Append('|');
        sb.Append("remarks=").Append(JsonSerializer.Serialize(r.Remarks?.Trim()));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
}