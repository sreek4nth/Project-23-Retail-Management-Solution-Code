using System.Text.Json;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Entities.Operations;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Operations;

// W2 slice 7 (check W2-08; OPS-01..06, OPS-12, OPS-16): operation status view.
// Status shown:
//   Posted    - posted_operations has the key (written in the posting transaction) or the request
//               finished with success. The reference comes from the stored result.
//   Failed    - the request finished with an error and nothing was posted.
//   Pending   - started less than PendingWindow ago, no outcome yet.
//   Uncertain - started earlier, no outcome was recorded (connection or server stopped) and no
//               posting exists for the key. Because a posting and its key row commit together,
//               nothing was posted; a retry with the same key is safe.
// A cashier sees own operations; owner / manager see the shops they can see.
public static class OperationStatusText
{
    public const string Posted = "Posted";
    public const string Failed = "Failed";
    public const string Pending = "Pending";
    public const string Uncertain = "Uncertain";
    public static readonly TimeSpan PendingWindow = TimeSpan.FromMinutes(2);

    public static string TypeName(string operationType) => operationType switch
    {
        OperationJournal.Sale => "Sale",
        OperationJournal.Return => "Return",
        OperationJournal.Exchange => "Exchange",
        OperationJournal.PurchaseReturn => "Purchase return",
        OperationJournal.SupplierPayment => "Supplier payment",
        OperationJournal.StockTransfer => "Stock transfer",
        OperationJournal.GoodsReceipt => "Goods receipt",
        OperationJournal.SupplierBill => "Supplier bill",
        OperationJournal.DirectPurchase => "Direct purchase",
        OperationJournal.CashDiscount => "Supplier cash discount",
        OperationJournal.CashDiscountReversal => "Cash discount reversal",
        OperationJournal.SupplierDocumentPost => "Supplier document posted",
        _ => operationType,
    };

    public static string Guidance(string status) => status switch
    {
        Posted => "Posted. Do not enter it again.",
        Failed => "Not posted. Fix the reason and try again.",
        Pending => "Still running or just stopped. Check again in a minute before retrying.",
        Uncertain => "The result was not recorded, and nothing was posted with this key. It is safe to try again.",
        _ => string.Empty,
    };
}

public class ListOperations_Query : IRequest<Result<ListOperations_Response>>
{
    public DateTime? From { get; set; }   // UTC, inclusive
    public DateTime? To { get; set; }     // UTC, exclusive
    public string? Status { get; set; }   // Posted / Failed / Pending / Uncertain
    public string? OperationType { get; set; }
    public Guid? UserId { get; set; }
    public Guid? ShopId { get; set; }
    public Guid? CounterId { get; set; }
    public string? Search { get; set; }   // operation key or correlation ID (exact)
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public class OperationItem
{
    public string OperationKey { get; set; } = string.Empty;
    public string OperationType { get; set; } = string.Empty;
    public string TypeName { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string Guidance { get; set; } = string.Empty;
    public DateTime StartedAt { get; set; }
    public DateTime LastAttemptAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public int AttemptCount { get; set; }
    public string? CorrelationId { get; set; }
    public int? HttpStatus { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
    public Guid UserId { get; set; }
    public string? UserName { get; set; }
    public string? ShopName { get; set; }
    public string? CounterName { get; set; }
    // Posted only: what was created (for example "Invoice INV/26-27/0012") and its record.
    public string? Reference { get; set; }
    public string? RecordKind { get; set; }   // sale / return / purchaseReturn / supplierPayment
    public Guid? RecordId { get; set; }
    // OPS-16: manager approvals used by a posted sale.
    public List<string> Approvals { get; set; } = new();
}

public class ListOperations_Response
{
    public List<OperationItem> Items { get; set; } = new();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public class ListOperations_Handler : IRequestHandler<ListOperations_Query, Result<ListOperations_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public ListOperations_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<ListOperations_Response>> Handle(ListOperations_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 100);
        var cutoff = DateTime.UtcNow - OperationStatusText.PendingWindow;

        var attempts = _db.OperationAttempts.AsNoTracking().Where(a => a.TenantId == tenantId);

        // Visibility: a cashier sees own operations only; others see the shops they can see.
        if (!RoleNames.IsManagerOrAbove(_user.Role))
        {
            attempts = attempts.Where(a => a.UserId == _user.UserId);
        }
        else
        {
            var visible = await ShopScopeService.VisibleShopIdsAsync(_db, tenantId, _user.UserId, _user.Role, ct);
            if (visible is not null)
            {
                var ids = visible.ToList();
                attempts = attempts.Where(a => a.ShopId == null || ids.Contains(a.ShopId.Value));
            }
        }

        if (request.From is DateTime from) { var f = AsUtc(from); attempts = attempts.Where(a => a.LastAttemptAt >= f); }
        if (request.To is DateTime to) { var t = AsUtc(to); attempts = attempts.Where(a => a.LastAttemptAt < t); }
        if (!string.IsNullOrWhiteSpace(request.OperationType)) attempts = attempts.Where(a => a.OperationType == request.OperationType);
        if (request.UserId is Guid uid) attempts = attempts.Where(a => a.UserId == uid);
        if (request.ShopId is Guid sid) attempts = attempts.Where(a => a.ShopId == sid);
        if (request.CounterId is Guid cid) attempts = attempts.Where(a => a.CounterId == cid);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var s = request.Search.Trim();
            attempts = attempts.Where(a => a.OperationKey == s || a.CorrelationId == s);
        }

        var rows = attempts.Select(a => new
        {
            Attempt = a,
            IsPosted = a.Status == OperationAttemptStatus.Posted
                || _db.PostedOperations.Any(p => p.TenantId == a.TenantId && p.OperationKey == a.OperationKey && p.OperationType == a.OperationType),
        });

        switch (request.Status)
        {
            case OperationStatusText.Posted:
                rows = rows.Where(r => r.IsPosted); break;
            case OperationStatusText.Failed:
                rows = rows.Where(r => !r.IsPosted && r.Attempt.Status == OperationAttemptStatus.Failed); break;
            case OperationStatusText.Pending:
                rows = rows.Where(r => !r.IsPosted && r.Attempt.Status == OperationAttemptStatus.Pending && r.Attempt.LastAttemptAt >= cutoff); break;
            case OperationStatusText.Uncertain:
                rows = rows.Where(r => !r.IsPosted && r.Attempt.Status == OperationAttemptStatus.Pending && r.Attempt.LastAttemptAt < cutoff); break;
            case null or "":
                break;
            default:
                return Result<ListOperations_Response>.Failure("Unknown status.", "invalid_status");
        }

        var total = await rows.CountAsync(ct);
        var pageRows = await rows.OrderByDescending(r => r.Attempt.LastAttemptAt)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        // Stored results of the posted ones (references).
        var keys = pageRows.Where(r => r.IsPosted).Select(r => r.Attempt.OperationKey).Distinct().ToList();
        Dictionary<(string, string), string> posted = keys.Count == 0
            ? new Dictionary<(string, string), string>()
            : (await _db.PostedOperations.AsNoTracking()
                    .Where(p => p.TenantId == tenantId && keys.Contains(p.OperationKey))
                    .Select(p => new { p.OperationKey, p.OperationType, p.ResponseJson })
                    .ToListAsync(ct))
                .ToDictionary(p => ((string, string))(p.OperationKey, p.OperationType), p => p.ResponseJson);

        var userIds = pageRows.Select(r => r.Attempt.UserId).Distinct().ToList();
        var users = await _db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var shopIds = pageRows.Where(r => r.Attempt.ShopId != null).Select(r => r.Attempt.ShopId!.Value).Distinct().ToList();
        var shops = await _db.Shops.AsNoTracking().Where(s => shopIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.Code + " - " + s.Name, ct);
        var counterIds = pageRows.Where(r => r.Attempt.CounterId != null).Select(r => r.Attempt.CounterId!.Value).Distinct().ToList();
        var counters = await _db.Counters.AsNoTracking().Where(c => counterIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        var items = new List<OperationItem>();
        foreach (var r in pageRows)
        {
            var a = r.Attempt;
            var status = r.IsPosted ? OperationStatusText.Posted
                : a.Status == OperationAttemptStatus.Failed ? OperationStatusText.Failed
                : a.LastAttemptAt >= cutoff ? OperationStatusText.Pending
                : OperationStatusText.Uncertain;
            var item = new OperationItem
            {
                OperationKey = a.OperationKey,
                OperationType = a.OperationType,
                TypeName = OperationStatusText.TypeName(a.OperationType),
                Status = status,
                Guidance = OperationStatusText.Guidance(status),
                StartedAt = a.StartedAt,
                LastAttemptAt = a.LastAttemptAt,
                FinishedAt = a.FinishedAt,
                AttemptCount = a.AttemptCount,
                CorrelationId = a.CorrelationId,
                HttpStatus = a.HttpStatus,
                ErrorCode = r.IsPosted ? null : a.ErrorCode,
                ErrorMessage = r.IsPosted ? null : a.ErrorMessage,
                UserId = a.UserId,
                UserName = users.GetValueOrDefault(a.UserId),
                ShopName = a.ShopId is Guid sh ? shops.GetValueOrDefault(sh) : null,
                CounterName = a.CounterId is Guid co ? counters.GetValueOrDefault(co) : null,
            };
            if (r.IsPosted && posted.TryGetValue((a.OperationKey, a.OperationType), out var json))
                DescribeResult(item, json);
            items.Add(item);
        }

        // OPS-16: approvals consumed by the posted sales on this page.
        var saleIds = items.Where(i => i.RecordKind == "sale" && i.RecordId != null).Select(i => i.RecordId!.Value).ToList();
        if (saleIds.Count > 0)
        {
            var approvals = await _db.ApprovalTokens.AsNoTracking()
                .Where(t => t.TenantId == tenantId && t.ConsumedAt != null && t.ReferenceEntityType == "Sale"
                            && t.ReferenceEntityId != null && saleIds.Contains(t.ReferenceEntityId.Value))
                .Select(t => new { SaleId = t.ReferenceEntityId!.Value, t.Purpose, t.ManagerUserId })
                .ToListAsync(ct);
            var managerIds = approvals.Select(x => x.ManagerUserId).Distinct().ToList();
            var managers = await _db.Users.AsNoTracking().Where(u => managerIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
            foreach (var item in items.Where(i => i.RecordKind == "sale"))
                item.Approvals = approvals.Where(x => x.SaleId == item.RecordId)
                    .Select(x => $"{x.Purpose} approved by {managers.GetValueOrDefault(x.ManagerUserId) ?? "a manager"}").ToList();
        }

        return Result<ListOperations_Response>.Success(new ListOperations_Response
        {
            Items = items, TotalCount = total, Page = page, PageSize = pageSize,
        });
    }

    // Query-string dates may bind as Local or Unspecified; the database compares UTC.
    private static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    // Reads the reference out of the stored posting result (the same JSON the client would have got).
    public static void DescribeResult(OperationItem item, string responseJson)
    {
        if (string.IsNullOrWhiteSpace(responseJson)) return;
        try
        {
            using var doc = JsonDocument.Parse(responseJson);
            var root = doc.RootElement;
            string? Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            Guid? Id(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && Guid.TryParse(v.GetString(), out var g) ? g : null;
            decimal? Num(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : null;

            switch (item.OperationType)
            {
                case OperationJournal.Sale:
                    item.Reference = $"Invoice {Str("InvoiceNumber")}";
                    item.RecordKind = "sale"; item.RecordId = Id("SaleId");
                    break;
                case OperationJournal.Return:
                    item.Reference = $"Return on invoice {Str("InvoiceNumber")}";
                    item.RecordKind = "return"; item.RecordId = Id("SaleReturnId");
                    break;
                case OperationJournal.Exchange:
                    item.Reference = $"Exchange: return on {Str("InvoiceNumber")}, new invoice {Str("ReplacementInvoiceNumber")}";
                    item.RecordKind = "return"; item.RecordId = Id("SaleReturnId");
                    break;
                case OperationJournal.PurchaseReturn:
                    item.Reference = $"Purchase return {Str("ReturnNumber")}";
                    item.RecordKind = "purchaseReturn"; item.RecordId = Id("PurchaseReturnId");
                    break;
                case OperationJournal.StockTransfer:
                    item.Reference = $"Stock transfer {Str("TransferNumber")}";
                    item.RecordKind = "stockTransfer"; item.RecordId = Id("StockTransferId");
                    break;
                case OperationJournal.GoodsReceipt:
                    item.Reference = $"Goods receipt {Str("ReceiptNumber")} against {Str("PoNumber")}";
                    item.RecordKind = "goodsReceipt"; item.RecordId = Id("GoodsReceiptId");
                    break;
                case OperationJournal.SupplierBill:
                    item.Reference = $"Supplier bill {Str("BillNumber")} ({Str("State")})";
                    item.RecordKind = "supplierBill"; item.RecordId = Id("SupplierBillId");
                    break;
                case OperationJournal.DirectPurchase:
                    item.Reference = $"Direct purchase {Str("PurchaseNumber")}: bill {Str("BillNumber")}, receipt {Str("ReceiptNumber")}";
                    item.RecordKind = "goodsReceipt"; item.RecordId = Id("GoodsReceiptId");
                    break;
                case OperationJournal.CashDiscount:
                case OperationJournal.CashDiscountReversal:
                    item.Reference = $"Cash discount {(Num("Amount") is decimal cd ? cd.ToString("0.00") : "")} on bill {Str("BillNumber")} ({Str("Status")})";
                    item.RecordKind = "supplierBill"; item.RecordId = Id("SupplierBillId");
                    break;
                case OperationJournal.SupplierDocumentPost:
                    item.Reference = $"Supplier document {Str("FileName")} ({Str("Status")})";
                    item.RecordKind = "supplierDocument"; item.RecordId = Id("DocumentId");
                    break;
                case OperationJournal.SupplierPayment:
                    item.Reference = Num("Amount") is decimal amount ? $"Supplier payment {amount:0.00}" : "Supplier payment";
                    item.RecordKind = "supplierPayment"; item.RecordId = Id("SupplierPaymentId");
                    break;
            }
        }
        catch (JsonException)
        {
            // keep the status; no reference
        }
    }
}
