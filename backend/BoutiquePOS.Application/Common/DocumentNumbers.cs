using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Common;

// W2 slice 8b: document numbers such as TRF/26-27/0001, from the invoice_series table (atomic
// upsert per tenant, financial year and series), the same way estimates are numbered.
public static class DocumentNumbers
{
    public static async Task<string> NextAsync(IAppDbContext db, Guid tenantId, string series, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var ist = TimeZoneInfo.ConvertTimeFromUtc(now, TimeZoneInfo.FindSystemTimeZoneById("India Standard Time"));
        var fyStart = ist.Month >= 4 ? ist.Year : ist.Year - 1;
        var fy = $"{fyStart.ToString()[2..]}-{(fyStart + 1).ToString()[2..]}";
        var storeId = Guid.Empty;
        await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO invoice_series (""Id"", ""Prefix"", ""CurrentNumber"", ""CreatedAt"", ""TenantId"", ""StoreId"", ""FinancialYear"", ""SeriesCode"")
            VALUES ({Guid.NewGuid()}, {series}, 1, {now}, {tenantId}, {storeId}, {fy}, {series})
            ON CONFLICT (""TenantId"", ""StoreId"", ""FinancialYear"", ""SeriesCode"") DO UPDATE
            SET ""CurrentNumber"" = invoice_series.""CurrentNumber"" + 1,
                ""UpdatedAt"" = {now}", ct);
        var current = await db.InvoiceSeries.AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.StoreId == storeId && s.FinancialYear == fy && s.SeriesCode == series)
            .Select(s => s.CurrentNumber)
            .FirstAsync(ct);
        return $"{series}/{fy}/{current:D4}";
    }
}
