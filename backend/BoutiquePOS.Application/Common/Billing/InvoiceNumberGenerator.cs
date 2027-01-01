using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace BoutiquePOS.Application.Common.Billing;

public interface IInvoiceNumberGenerator
{
    Task<string> GenerateNextInvoiceNumberAsync(CancellationToken cancellationToken = default);
}

public class InvoiceNumberGenerator : IInvoiceNumberGenerator
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public InvoiceNumberGenerator(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<string> GenerateNextInvoiceNumberAsync(CancellationToken cancellationToken = default)
    {
        var tenantId = _tenantContext.TenantId;
        var now = DateTime.UtcNow;
        
        // Calculate Indian Financial Year (April 1 to March 31)
        var istZone = TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
        var istNow = TimeZoneInfo.ConvertTimeFromUtc(now, istZone);
        
        var fyStartYear = istNow.Month >= 4 ? istNow.Year : istNow.Year - 1;
        var fyEndYear = fyStartYear + 1;
        var fyShort = $"{fyStartYear.ToString()[2..]}-{fyEndYear.ToString()[2..]}"; // e.g. "25-26"
        
        // StoreId is mocked as Guid.Empty for now until Multi-Store phase
        var storeId = Guid.Empty; 
        var seriesCode = "INV";
        var prefix = "INV";

        // One atomic statement: create the series row on first use, otherwise add 1.
        // Row lock is held until transaction ends.
        await _context.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO invoice_series (""Id"", ""Prefix"", ""CurrentNumber"", ""CreatedAt"", ""TenantId"", ""StoreId"", ""FinancialYear"", ""SeriesCode"")
            VALUES ({Guid.NewGuid()}, {prefix}, 1, {now}, {tenantId}, {storeId}, {fyShort}, {seriesCode})
            ON CONFLICT (""TenantId"", ""StoreId"", ""FinancialYear"", ""SeriesCode"") DO UPDATE
            SET ""CurrentNumber"" = invoice_series.""CurrentNumber"" + 1,
                ""UpdatedAt"" = {now}", cancellationToken);

        var series = await _context.InvoiceSeries
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.StoreId == storeId && s.FinancialYear == fyShort && s.SeriesCode == seriesCode)
            .Select(s => new { s.Prefix, s.CurrentNumber })
            .FirstAsync(cancellationToken);

        return $"{series.Prefix}/{fyShort}/{series.CurrentNumber:D4}";
    }

    /// <summary>
    /// ENH-16: the number the next saved bill would get now, read only. Nothing is reserved or written, so the
    /// series keeps no gaps; another counter may save first, and that bill then gets the following number.
    /// Same series as GenerateNextInvoiceNumberAsync: tenant, store Guid.Empty, Indian financial year, "INV".
    /// </summary>
    public static async Task<string> PeekNextInvoiceNumberAsync(IAppDbContext context, Guid tenantId, DateTime utcNow, CancellationToken cancellationToken = default)
    {
        var istZone = TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
        var istNow = TimeZoneInfo.ConvertTimeFromUtc(utcNow, istZone);
        var fyStartYear = istNow.Month >= 4 ? istNow.Year : istNow.Year - 1;
        var fyShort = $"{fyStartYear.ToString()[2..]}-{(fyStartYear + 1).ToString()[2..]}";
        var storeId = Guid.Empty;
        const string seriesCode = "INV";
        const string prefix = "INV";

        var current = await context.InvoiceSeries
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.StoreId == storeId && s.FinancialYear == fyShort && s.SeriesCode == seriesCode)
            .Select(s => new { s.Prefix, s.CurrentNumber })
            .FirstOrDefaultAsync(cancellationToken);

        return current == null
            ? $"{prefix}/{fyShort}/{1:D4}"
            : $"{current.Prefix}/{fyShort}/{current.CurrentNumber + 1:D4}";
    }
}
