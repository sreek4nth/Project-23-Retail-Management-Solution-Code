using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.GoodsReceipts.Create;
using BoutiquePOS.Application.Features.SupplierBills;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Purchasing;

// W3 slice 2 (NR-11, NR-14, NR-17; check W3-01): direct purchase - goods bought and billed at once,
// without a separate purchase order. One posting, one transaction, through the normal paths:
//   1. an order marked IsDirectPurchase is created already approved (number DP/yy-yy/nnnn),
//   2. the normal goods receipt adds the stock once, at the chosen place (ManageStock checked there),
//   3. the normal supplier bill, matched line by line to that receipt, records the payable once.
// The bill adds no stock and the receipt adds no payable, so nothing is counted twice. An
// Idempotency-Key is required: a retry replays the first result. Tax amounts are the values printed
// on the supplier's bill (no tax or costing rule is applied here; DEC-04 is open).
public class PostDirectPurchase_Command : IRequest<Result<DirectPurchase_Response>>
{
    public string? OperationKey { get; set; }   // from the Idempotency-Key header
    public Guid SupplierId { get; set; }
    public string BillNumber { get; set; } = string.Empty;
    public DateOnly BillDate { get; set; }
    public StockLocationKind? ReceivingKind { get; set; }
    public Guid? ReceivingLocationId { get; set; }
    public string? Remarks { get; set; }
    // W3 slice 3: bill-level cost parts as printed on the bill (default 0).
    public decimal BillDiscountAmount { get; set; }
    public decimal FreightAmount { get; set; }
    public decimal OtherChargesAmount { get; set; }
    public decimal RoundingAmount { get; set; }
    public List<DirectPurchaseLineInput> Lines { get; set; } = new();
}

public class DirectPurchaseLineInput
{
    public Guid ProductVariantId { get; set; }
    public int Quantity { get; set; }            // base unit, paid
    public int FreeQuantity { get; set; }        // W3 slice 3: free units (base unit; needs DEC-04a rule)
    public decimal LineDiscountAmount { get; set; }   // W3 slice 3: as printed on the bill
    public decimal UnitCost { get; set; }        // per base unit, before tax, as billed
    public decimal TaxRate { get; set; }         // % as printed on the bill (18 = 18%); stored on the bill line as 0.18
    public decimal TaxAmount { get; set; }       // as printed on the bill
}

public class DirectPurchase_Response
{
    public Guid PurchaseOrderId { get; set; }
    public string PurchaseNumber { get; set; } = string.Empty;
    public Guid GoodsReceiptId { get; set; }
    public string ReceiptNumber { get; set; } = string.Empty;
    public Guid SupplierBillId { get; set; }
    public string BillNumber { get; set; } = string.Empty;
    public string BillState { get; set; } = string.Empty;
    public decimal GrandTotal { get; set; }
    public string? ReceivingLabel { get; set; }
    public string? CostingStatus { get; set; }   // W3 slice 3
    public bool IsReplay { get; set; }
}

public static class DirectPurchaseErrors
{
    public const string Invalid = "direct_purchase_invalid";
    public const string NotFound = "supplier_not_found";
    public const string Duplicate = "duplicate_bill";
    public const string KeyConflict = "operation_key_conflict";
}

public class PostDirectPurchase_Handler : IRequestHandler<PostDirectPurchase_Command, Result<DirectPurchase_Response>>
{
    public const string OperationTypeName = "DirectPurchase";
    public const int MaxKeyLength = 56;   // ":gr" / ":bill" are added for the inner postings (64 max)

    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public PostDirectPurchase_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<DirectPurchase_Response>> Handle(PostDirectPurchase_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<DirectPurchase_Response> Fail(string message, string? code) =>
            Result<DirectPurchase_Response>.Failure(message, code ?? DirectPurchaseErrors.Invalid);

        var key = request.OperationKey?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > MaxKeyLength)
            return Fail($"An Idempotency-Key header (up to {MaxKeyLength} characters) is required.", DirectPurchaseErrors.Invalid);
        var billNumber = request.BillNumber?.Trim() ?? string.Empty;
        if (billNumber.Length is 0 or > 100)
            return Fail("Enter the supplier's bill number (up to 100 characters).", DirectPurchaseErrors.Invalid);
        var todayIst = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("India Standard Time")));
        if (request.BillDate == default || request.BillDate > todayIst)
            return Fail("The bill date is needed and cannot be in the future.", DirectPurchaseErrors.Invalid);
        if (request.Lines.Count is 0 or > 100)
            return Fail("Add between 1 and 100 items.", DirectPurchaseErrors.Invalid);
        if (request.Lines.Select(l => l.ProductVariantId).Distinct().Count() != request.Lines.Count)
            return Fail("An item can be on the purchase only once.", DirectPurchaseErrors.Invalid);
        // Unit cost to 2 decimals: the goods receipt keeps receipt costs in paise (numeric(18,2)).
        if (request.Lines.Any(l => l.Quantity <= 0 || l.FreeQuantity < 0 || l.UnitCost <= 0m || decimal.Round(l.UnitCost, 2) != l.UnitCost
                                   || l.LineDiscountAmount < 0m || decimal.Round(l.LineDiscountAmount, 2) != l.LineDiscountAmount
                                   || l.LineDiscountAmount > l.Quantity * l.UnitCost
                                   || l.TaxRate < 0m || l.TaxRate > 100m || decimal.Round(l.TaxRate, 2) != l.TaxRate
                                   || l.TaxAmount < 0m || decimal.Round(l.TaxAmount, 2) != l.TaxAmount))
            return Fail("Each item needs a quantity above zero, free units of zero or more, a cost above zero (2 decimals), a discount no more than the line value, a GST rate from 0 to 100 (2 decimals) and a tax amount of zero or more (2 decimals).",
                DirectPurchaseErrors.Invalid);
        if (request.Remarks is { Length: > 500 })
            return Fail("Remarks can be up to 500 characters.", DirectPurchaseErrors.Invalid);

        var supplier = await _db.Suppliers.AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.Id == request.SupplierId && s.IsActive)
            .Select(s => new { s.Id, s.Name })
            .FirstOrDefaultAsync(ct);
        if (supplier is null)
            return Fail("Supplier not found or not active.", DirectPurchaseErrors.NotFound);

        var variantIds = request.Lines.Select(l => l.ProductVariantId).ToList();
        var activeVariants = await _db.ProductVariants.AsNoTracking()
            .CountAsync(v => v.TenantId == tenantId && variantIds.Contains(v.Id) && v.IsActive, ct);
        if (activeVariants != variantIds.Count)
            return Fail("One of the items was not found or is not active.", DirectPurchaseErrors.Invalid);

        var fingerprint = Fingerprint(request, billNumber);
        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;

        var claimed = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO posted_operations (""Id"", ""CreatedAt"", ""TenantId"", ""OperationKey"", ""OperationType"", ""RequestFingerprint"", ""ResponseJson"")
            VALUES ({Guid.NewGuid()}, {DateTime.UtcNow}, {tenantId}, {key}, {OperationTypeName}, {fingerprint}, {string.Empty})
            ON CONFLICT (""TenantId"", ""OperationKey"") DO NOTHING", ct);
        if (claimed == 0)
        {
            var existing = await _db.PostedOperations.AsNoTracking()
                .Where(o => o.TenantId == tenantId && o.OperationKey == key)
                .Select(o => new { o.OperationType, o.RequestFingerprint, o.ResponseJson })
                .FirstAsync(ct);
            if (existing.OperationType != OperationTypeName || existing.RequestFingerprint != fingerprint)
                return Fail("This Idempotency-Key was already used with a different request.", DirectPurchaseErrors.KeyConflict);
            var replay = JsonSerializer.Deserialize<DirectPurchase_Response>(existing.ResponseJson)
                ?? throw new InvalidOperationException("Stored direct purchase result could not be read.");
            replay.IsReplay = true;
            return Result<DirectPurchase_Response>.Success(replay);
        }

        // Same supplier + bill number twice is refused (also checked again, under a lock, by the bill).
        await _db.Database.ExecuteSqlInterpolatedAsync($@"
            SELECT 1 FROM ""Suppliers"" WHERE ""TenantId"" = {tenantId} AND ""Id"" = {request.SupplierId} FOR UPDATE", ct);
        if (await _db.SupplierBills.AnyAsync(b => b.TenantId == tenantId && b.SupplierId == request.SupplierId
                                                 && b.BillNumber == billNumber && b.State != SupplierBillState.Voided, ct))
            return Fail($"Bill '{billNumber}' of this supplier is already recorded.", DirectPurchaseErrors.Duplicate);

        // 1. The order, already approved.
        var now = DateTime.UtcNow;
        var order = new PurchaseOrder
        {
            TenantId = tenantId,
            PoNumber = await DocumentNumbers.NextAsync(_db, tenantId, "DP", ct),
            SupplierId = request.SupplierId,
            Status = PurchaseOrderStatus.Approved,
            OrderDate = request.BillDate,
            Remarks = $"Direct purchase, supplier bill {billNumber}",
            TotalExpectedCost = request.Lines.Sum(l => l.Quantity * l.UnitCost),
            CreatedByUserId = _user.UserId,
            SubmittedByUserId = _user.UserId, SubmittedAt = now,
            ApprovedByUserId = _user.UserId, ApprovedAt = now,
            IsDirectPurchase = true,
            CreatedAt = now,
        };
        var orderLines = request.Lines.Select(l => new PurchaseOrderLineItem
        {
            TenantId = tenantId,
            PurchaseOrderId = order.Id,
            ProductVariantId = l.ProductVariantId,
            OrderedQuantity = l.Quantity,
            ExpectedCostPrice = l.UnitCost,
            LineTotal = l.Quantity * l.UnitCost,
            CreatedAt = now,
        }).ToList();
        _db.PurchaseOrders.Add(order);
        _db.PurchaseOrderLineItems.AddRange(orderLines);
        await _db.SaveChangesAsync(ct);

        // 2. The goods receipt: stock once, at the chosen place.
        var receipt = await new GoodsReceipt_Create_Handler(_db, _tenant, _user, _audit).Handle(new GoodsReceipt_Create_Command
        {
            OperationKey = key + ":gr",
            PurchaseOrderId = order.Id,
            ReceivedDate = request.BillDate,
            Remarks = request.Remarks?.Trim(),
            ReceivingKind = request.ReceivingKind,
            ReceivingLocationId = request.ReceivingLocationId,
            LineItems = request.Lines.Zip(orderLines, (input, l) => new GoodsReceipt_LineItem_Dto
            {
                PurchaseOrderLineItemId = l.Id,
                ReceivedQuantity = (int)l.OrderedQuantity,
                FreeQuantity = input.FreeQuantity,
                ActualCostPrice = l.ExpectedCostPrice,
            }).ToList(),
        }, ct);
        if (!receipt.IsSuccess)
            return Fail(receipt.Error ?? "The goods could not be received.", receipt.Code);

        var receiptLines = await _db.GoodsReceiptLineItems.AsNoTracking()
            .Where(g => g.TenantId == tenantId && g.GoodsReceiptId == receipt.Data!.GoodsReceiptId)
            .Select(g => new { g.Id, g.PurchaseOrderLineItemId })
            .ToDictionaryAsync(g => g.PurchaseOrderLineItemId, g => g.Id, ct);

        // 3. The supplier bill, matched to the receipt: the payable once.
        var number = 0;
        var bill = await new PostSupplierBill_Handler(_db, _tenant, _user, _audit).Handle(new PostSupplierBill_Command
        {
            OperationKey = key + ":bill",
            SupplierId = request.SupplierId,
            PurchaseOrderId = order.Id,
            BillNumber = billNumber,
            BillDate = request.BillDate,
            Remarks = request.Remarks?.Trim(),
            BillDiscountAmount = request.BillDiscountAmount,
            FreightAmount = request.FreightAmount,
            OtherChargesAmount = request.OtherChargesAmount,
            RoundingAmount = request.RoundingAmount,
            Lines = request.Lines.Zip(orderLines, (input, line) => new PostSupplierBill_LineInput
            {
                LineNumber = ++number,
                ProductVariantId = input.ProductVariantId,
                BilledQuantity = input.Quantity,
                BilledUnitCost = input.UnitCost,
                // Supplier bill lines keep the rate as a fraction (C4: 0.18 = 18%).
                LineTaxRate = input.TaxRate / 100m,
                LineTaxAmount = input.TaxAmount,
                FreeQuantity = input.FreeQuantity,
                LineDiscountAmount = input.LineDiscountAmount,
                MatchedGoodsReceiptLineItemId = receiptLines[line.Id],
            }).ToList(),
        }, ct);
        if (!bill.IsSuccess)
            return Fail(bill.Error ?? "The supplier bill could not be recorded.", bill.Code);
        if (bill.Data!.State != nameof(SupplierBillState.Posted))
            return Fail("The bill did not match the receipt, so nothing was posted.", DirectPurchaseErrors.Invalid);

        var response = new DirectPurchase_Response
        {
            PurchaseOrderId = order.Id,
            PurchaseNumber = order.PoNumber,
            GoodsReceiptId = receipt.Data!.GoodsReceiptId,
            ReceiptNumber = receipt.Data.ReceiptNumber,
            SupplierBillId = bill.Data.SupplierBillId,
            BillNumber = bill.Data.BillNumber,
            BillState = bill.Data.State,
            GrandTotal = bill.Data.GrandTotal,
            ReceivingLabel = receipt.Data.ReceivingLabel,
            CostingStatus = bill.Data.CostingStatus,
        };

        await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE posted_operations SET ""ResponseJson"" = {JsonSerializer.Serialize(response)}, ""UpdatedAt"" = {DateTime.UtcNow}
            WHERE ""TenantId"" = {tenantId} AND ""OperationKey"" = {key}", ct);
        if (tx is not null)
            await tx.CommitAsync(ct);
        return Result<DirectPurchase_Response>.Success(response);
    }

    private static string Fingerprint(PostDirectPurchase_Command r, string billNumber)
    {
        var sb = new StringBuilder();
        sb.Append(r.SupplierId.ToString("D")).Append('|').Append(JsonSerializer.Serialize(billNumber)).Append('|')
          .Append(r.BillDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|')
          .Append(r.ReceivingKind?.ToString() ?? "-").Append(':').Append(r.ReceivingLocationId?.ToString("D") ?? "-").Append('|');
        foreach (var l in r.Lines.OrderBy(l => l.ProductVariantId))
            sb.Append(l.ProductVariantId.ToString("D")).Append('=').Append(l.Quantity.ToString(CultureInfo.InvariantCulture)).Append('@')
              .Append(l.UnitCost.ToString("0.####", CultureInfo.InvariantCulture)).Append('t')
              .Append(l.TaxRate.ToString("0.####", CultureInfo.InvariantCulture)).Append('/')
              .Append(l.TaxAmount.ToString("0.##", CultureInfo.InvariantCulture)).Append('f')
              .Append(l.FreeQuantity.ToString(CultureInfo.InvariantCulture)).Append('d')
              .Append(l.LineDiscountAmount.ToString("0.##", CultureInfo.InvariantCulture)).Append('|');
        sb.Append("parts=").Append(r.BillDiscountAmount.ToString("0.##", CultureInfo.InvariantCulture)).Append('/')
          .Append(r.FreightAmount.ToString("0.##", CultureInfo.InvariantCulture)).Append('/')
          .Append(r.OtherChargesAmount.ToString("0.##", CultureInfo.InvariantCulture)).Append('/')
          .Append(r.RoundingAmount.ToString("0.##", CultureInfo.InvariantCulture)).Append('|');
        sb.Append("remarks=").Append(JsonSerializer.Serialize(r.Remarks?.Trim()));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
}
