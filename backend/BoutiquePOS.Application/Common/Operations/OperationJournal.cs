using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Common.Operations;

// W2 slice 7 (check W2-08; OPS-02, OPS-03, OPS-06, OPS-12): records each keyed posting request
// outside the posting transaction, so a failure before commit is kept and an attempt whose outcome
// was never recorded stays visible as Pending (then Uncertain). Statements commit on their own;
// they never touch the posting itself. A posted attempt is never changed back to failed.
public static class OperationJournal
{
    // Operation type names, the same as the handlers' posted_operations type names.
    public const string Sale = "CompleteSale";
    public const string Return = "ProcessReturn";
    public const string Exchange = "ProcessExchange";
    public const string PurchaseReturn = "PostPurchaseReturn";
    public const string SupplierPayment = "RecordSupplierPayment";
    public const string StockTransfer = "StockTransfer";   // W2 slice 8b
    public const string GoodsReceipt = "GoodsReceipt";     // W3 slice 1
    public const string SupplierBill = "PostSupplierBill"; // W3 slice 2
    public const string DirectPurchase = "DirectPurchase"; // W3 slice 2
    public const string CashDiscount = "SupplierCashDiscount";                 // W3 slice 4
    public const string CashDiscountReversal = "SupplierCashDiscountReversal"; // W3 slice 4
    public const string SupplierDocumentPost = "SupplierDocumentPost";         // W3 slice 5 (journal only)
    // W4 slice 8 (UX-05): journal only, so a lost response on these W4 screens can be checked by its operation ID.
    public const string Expense = "RecordExpense";
    public const string DayBookClose = "CloseDayBook";
    public const string TenderCheck = "CheckTender";
    public const string DeliveryCreate = "CreateDelivery";
    public const string DeliveryStep = "DeliveryStep";
    public const string CommissionPayout = "CommissionPayout";   // W5 slice 1
    public const string PainterLink = "PainterLink";             // W5 slice 1
    public const string InvoicePrint = "InvoicePrint";           // W5 slice 3
    public const string CatalogImport = "CatalogImportJob";      // W5 slice 4
    public const string OpeningImport = "OpeningImportJob";      // W6-1a

    public const int MaxKeyLength = 64;
    public const int MaxMessageLength = 300;

    public static async Task StartAsync(IAppDbContext db, Guid tenantId, string operationType, string operationKey,
        string? correlationId, Guid userId, CancellationToken ct = default)
    {
        // Shop and counter of the user's open shift, if any (for the shop / counter filters).
        var shift = await db.Shifts.AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.CashierUserId == userId && s.Status == ShiftStatus.Open)
            .OrderByDescending(s => s.OpenedAt)
            .Select(s => new { s.ShopId, s.CounterId })
            .FirstOrDefaultAsync(ct);
        var now = DateTime.UtcNow;
        var correlation = Cut(correlationId, 100);

        await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO operation_attempts (""Id"", ""CreatedAt"", ""TenantId"", ""OperationKey"", ""OperationType"", ""Status"",
                ""CorrelationId"", ""UserId"", ""ShopId"", ""CounterId"", ""StartedAt"", ""LastAttemptAt"", ""AttemptCount"")
            VALUES ({Guid.NewGuid()}, {now}, {tenantId}, {operationKey}, {operationType}, {"Pending"},
                {correlation}, {userId}, {shift?.ShopId}, {shift?.CounterId}, {now}, {now}, {1})
            ON CONFLICT (""TenantId"", ""OperationType"", ""OperationKey"") DO UPDATE SET
                ""AttemptCount"" = operation_attempts.""AttemptCount"" + 1,
                ""CorrelationId"" = EXCLUDED.""CorrelationId"",
                ""LastAttemptAt"" = EXCLUDED.""LastAttemptAt"",
                ""UpdatedAt"" = EXCLUDED.""CreatedAt"",
                ""FinishedAt"" = CASE WHEN operation_attempts.""Status"" = 'Posted' THEN operation_attempts.""FinishedAt"" ELSE NULL END,
                ""Status"" = CASE WHEN operation_attempts.""Status"" = 'Posted' THEN 'Posted' ELSE 'Pending' END", ct);
    }

    public static Task PostedAsync(IAppDbContext db, Guid tenantId, string operationType, string operationKey,
        int httpStatus, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        return db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE operation_attempts SET ""Status"" = 'Posted', ""FinishedAt"" = {now}, ""UpdatedAt"" = {now},
                ""HttpStatus"" = {httpStatus}, ""ErrorCode"" = NULL, ""ErrorMessage"" = NULL
            WHERE ""TenantId"" = {tenantId} AND ""OperationType"" = {operationType} AND ""OperationKey"" = {operationKey}", ct);
    }

    // message must be the safe, user-facing error text (never an exception message or stack trace).
    public static Task FailedAsync(IAppDbContext db, Guid tenantId, string operationType, string operationKey,
        int httpStatus, string? errorCode, string? message, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var code = Cut(errorCode, 100);
        var text = Cut(message, MaxMessageLength);
        return db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE operation_attempts SET ""Status"" = 'Failed', ""FinishedAt"" = {now}, ""UpdatedAt"" = {now},
                ""HttpStatus"" = {httpStatus}, ""ErrorCode"" = {code}, ""ErrorMessage"" = {text}
            WHERE ""TenantId"" = {tenantId} AND ""OperationType"" = {operationType} AND ""OperationKey"" = {operationKey}
              AND ""Status"" <> 'Posted'", ct);
    }

    private static string? Cut(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Length <= max ? value : value[..max];
}
