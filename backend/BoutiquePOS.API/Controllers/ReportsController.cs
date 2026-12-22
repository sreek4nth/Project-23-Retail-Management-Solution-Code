// BoutiquePOS.API/Controllers/ReportsController.cs
// Phase 6 — Owner-only reporting endpoints.
// All endpoints are tenant-aware via ITenantContext (resolved from JWT in handler).
// No hardcoded tenantId, userId, or connection strings.

using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Reports.Customers;
using BoutiquePOS.Application.Features.Reports.Inventory;
using BoutiquePOS.Application.Features.Reports.Products;
using BoutiquePOS.Application.Features.Reports.Sales;
using BoutiquePOS.Application.Features.Reports.Tax;
using BoutiquePOS.Application.Features.Reports.InventoryValuation;
using BoutiquePOS.Application.Features.Reports.SupplierPayables;
using BoutiquePOS.Application.Features.Reports.CustomerBalances;
using BoutiquePOS.Application.Features.Reports.Margin;
using BoutiquePOS.Application.Common.Export;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = PolicyNames.RequireOwner)]
public class ReportsController : ControllerBase
{
    private readonly ISender _sender;

    public ReportsController(ISender sender)
    {
        _sender = sender;
    }

    // ── 6.2 Sales Report ─────────────────────────────────────────────────────

    /// <summary>
    /// Sales report for a date range.
    /// GroupBy: "Daily" | "Weekly" | "Monthly"
    /// </summary>
    [HttpGet("sales")]
    public async Task<IActionResult> GetSalesReport(
        [FromQuery] string fromDate,
        [FromQuery] string toDate,
        [FromQuery] string groupBy = "Daily",
        CancellationToken ct = default)
    {
        if (!DateOnly.TryParse(fromDate, out var from))
            return BadRequest("Invalid fromDate. Use yyyy-MM-dd format.");

        if (!DateOnly.TryParse(toDate, out var to))
            return BadRequest("Invalid toDate. Use yyyy-MM-dd format.");

        if (from > to)
            return BadRequest("fromDate must not be later than toDate.");

        var validGroupBy = new[] { "Daily", "Weekly", "Monthly" };
        if (!validGroupBy.Contains(groupBy))
            return BadRequest("groupBy must be one of: Daily, Weekly, Monthly.");

        var result = await _sender.Send(new GetSalesReport_Query(from, to, groupBy), ct);
        return result.IsSuccess ? Ok(result.Data) : BadRequest(result.Error);
    }

    // ── 6.3 Inventory — Stock Movement Summary ───────────────────────────────

    /// <summary>
    /// Per-variant stock movement summary: stock-in, adjustments, sales, returns.
    /// fromDate and toDate are optional (omit to get all-time).
    /// </summary>
    [HttpGet("stock-movement")]
    public async Task<IActionResult> GetStockMovement(
        [FromQuery] string? fromDate = null,
        [FromQuery] string? toDate   = null,
        CancellationToken ct = default)
    {
        DateOnly? from = null, to = null;

        if (fromDate is not null && !DateOnly.TryParse(fromDate, out var parsedFrom))
            return BadRequest("Invalid fromDate. Use yyyy-MM-dd format.");
        else if (fromDate is not null)
            from = DateOnly.Parse(fromDate);

        if (toDate is not null && !DateOnly.TryParse(toDate, out var parsedTo))
            return BadRequest("Invalid toDate. Use yyyy-MM-dd format.");
        else if (toDate is not null)
            to = DateOnly.Parse(toDate);

        var result = await _sender.Send(new GetStockMovementSummary_Query(from, to), ct);
        return result.IsSuccess ? Ok(result.Data) : BadRequest(result.Error);
    }

    // ── 6.4 Product Analytics ────────────────────────────────────────────────

    /// <summary>
    /// Top-selling products, slow movers, category performance, variant performance.
    /// </summary>
    [HttpGet("products")]
    public async Task<IActionResult> GetProductAnalytics(
        [FromQuery] string fromDate,
        [FromQuery] string toDate,
        [FromQuery] int    topN = 10,
        CancellationToken ct = default)
    {
        if (!DateOnly.TryParse(fromDate, out var from))
            return BadRequest("Invalid fromDate. Use yyyy-MM-dd format.");

        if (!DateOnly.TryParse(toDate, out var to))
            return BadRequest("Invalid toDate. Use yyyy-MM-dd format.");

        if (topN is < 1 or > 100)
            return BadRequest("topN must be between 1 and 100.");

        var result = await _sender.Send(new GetProductAnalytics_Query(from, to, topN), ct);
        return result.IsSuccess ? Ok(result.Data) : BadRequest(result.Error);
    }

    // ── 6.5 Customer Analytics ───────────────────────────────────────────────

    /// <summary>
    /// Top customers by spend, repeat customers, purchase counts and dates.
    /// Only includes invoices linked to a registered customer.
    /// </summary>
    [HttpGet("customers")]
    public async Task<IActionResult> GetCustomerAnalytics(
        [FromQuery] string fromDate,
        [FromQuery] string toDate,
        [FromQuery] int    topN = 10,
        CancellationToken ct = default)
    {
        if (!DateOnly.TryParse(fromDate, out var from))
            return BadRequest("Invalid fromDate. Use yyyy-MM-dd format.");

        if (!DateOnly.TryParse(toDate, out var to))
            return BadRequest("Invalid toDate. Use yyyy-MM-dd format.");

        if (topN is < 1 or > 100)
            return BadRequest("topN must be between 1 and 100.");

        var result = await _sender.Send(new GetCustomerAnalytics_Query(from, to, topN), ct);
        return result.IsSuccess ? Ok(result.Data) : BadRequest(result.Error);
    }
    // ── Tax / HSN summary (C4 Phase F) ──────────────────────────────────────

    /// <summary>
    /// Tax and HSN summary by business date range (DEC-08 cutoff).
    /// format = json (default) or csv. Owner-only via the class policy.
    /// </summary>
    [HttpGet("tax-hsn")]
    public async Task<IActionResult> GetTaxHsnReport(
        [FromQuery] string fromDate,
        [FromQuery] string toDate,
        [FromQuery] string format = "json",
        CancellationToken ct = default)
    {
        if (!DateOnly.TryParse(fromDate, out var from))
            return BadRequest("Invalid fromDate. Use yyyy-MM-dd format.");

        if (!DateOnly.TryParse(toDate, out var to))
            return BadRequest("Invalid toDate. Use yyyy-MM-dd format.");

        if (from > to)
            return BadRequest("fromDate must not be later than toDate.");

        if (format != "json" && format != "csv")
            return BadRequest("format must be json or csv.");

        var result = await _sender.Send(new GetTaxHsnReport_Query(from, to), ct);
        if (!result.IsSuccess)
            return BadRequest(result.Error);

        if (format == "json")
            return Ok(result.Data);

        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var headers = new[] { "HsnCode", "GstRate", "Quantity", "LineCount", "TaxableAmount", "GstAmount", "LineAmount" };
        var rows = result.Data!.Rows.Select(r => (IEnumerable<string?>)new string?[]
        {
            r.HsnCode,
            r.GstRate.ToString("0.####", inv),
            r.Quantity.ToString("0.###", inv),
            r.LineCount.ToString(inv),
            r.TaxableAmount.ToString("0.00", inv),
            r.GstAmount.ToString("0.00", inv),
            r.LineAmount.ToString("0.00", inv),
        });

        var csv = CsvExporter.BuildCsv(headers, rows, new HashSet<int> { 0 });
        var bytes = CsvExporter.ToUtf8Bytes(csv);
        return File(bytes, "text/csv", "tax-hsn_" + from.ToString("yyyy-MM-dd") + "_" + to.ToString("yyyy-MM-dd") + ".csv");
    }

    // Customer balances (C4 Phase F)
    [HttpGet("customer-balances")]
    public async Task<IActionResult> GetCustomerBalancesReport([FromQuery] string format = "json", [FromQuery] Guid? legalEntityId = null, CancellationToken ct = default)
    {
        if (format != "json" && format != "csv") return BadRequest("format must be json or csv.");
        var result = await _sender.Send(new GetCustomerBalancesReport_Query(legalEntityId), ct);
        if (!result.IsSuccess) return BadRequest(result.Error);
        if (format == "json") return Ok(result.Data);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        // C4 D (disclosed gap): UnagedBalance exists on the DTO/JSON response but was
        // missing from the CSV export - appended last so it does not shift any
        // existing column's position for consumers already parsing this CSV by index.
        var headers = new[] { "CustomerId", "Name", "MobileNumber", "PostedBalance", "PendingAuthorized", "ApprovedLimit", "OverLimit", "Age0To30", "Age31To60", "Age61To90", "Age90Plus", "UnagedBalance" };
        var rows = result.Data!.Rows.Select(r => (IEnumerable<string?>)new string?[] {
            r.CustomerId.ToString(), r.Name, r.MobileNumber,
            r.PostedBalance.ToString("0.00", inv), r.PendingAuthorized.ToString("0.00", inv),
            r.ApprovedLimit?.ToString("0.00", inv), r.OverLimit ? "Yes" : "No",
            r.Age0To30.ToString("0.00", inv), r.Age31To60.ToString("0.00", inv),
            r.Age61To90.ToString("0.00", inv), r.Age90Plus.ToString("0.00", inv),
            r.UnagedBalance.ToString("0.00", inv) });
        var csv = CsvExporter.BuildCsv(headers, rows, new HashSet<int> { 2 });
        return File(CsvExporter.ToUtf8Bytes(csv), "text/csv", "customer-balances.csv");
    }

    // Supplier payables (C4 Phase F)
    [HttpGet("supplier-payables")]
    public async Task<IActionResult> GetSupplierPayablesReport([FromQuery] string format = "json", [FromQuery] Guid? legalEntityId = null, CancellationToken ct = default)
    {
        if (format != "json" && format != "csv") return BadRequest("format must be json or csv.");
        var result = await _sender.Send(new GetSupplierPayablesReport_Query(legalEntityId), ct);
        if (!result.IsSuccess) return BadRequest(result.Error);
        if (format == "json") return Ok(result.Data);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var headers = new[] { "SupplierCode", "SupplierId", "Name", "PayableBalance", "UnbilledReceiptValue", "Age0To30", "Age31To60", "Age61To90", "Age90Plus" };
        var rows = result.Data!.Rows.Select(r => (IEnumerable<string?>)new string?[] {
            r.SupplierCode, r.SupplierId.ToString(), r.Name,
            r.PayableBalance.ToString("0.00", inv), r.UnbilledReceiptValue.ToString("0.00", inv),
            r.Age0To30.ToString("0.00", inv), r.Age31To60.ToString("0.00", inv),
            r.Age61To90.ToString("0.00", inv), r.Age90Plus.ToString("0.00", inv) });
        var csv = CsvExporter.BuildCsv(headers, rows, new HashSet<int> { 0 });
        return File(CsvExporter.ToUtf8Bytes(csv), "text/csv", "supplier-payables.csv");
    }

    // Inventory valuation (C4 Phase F)
    [HttpGet("inventory-valuation")]
    public async Task<IActionResult> GetInventoryValuationReport([FromQuery] string format = "json", CancellationToken ct = default)
    {
        if (format != "json" && format != "csv") return BadRequest("format must be json or csv.");
        var result = await _sender.Send(new GetInventoryValuationReport_Query(), ct);
        if (!result.IsSuccess) return BadRequest(result.Error);
        if (format == "json") return Ok(result.Data);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var headers = new[] { "Sku", "ProductName", "SellableQuantity", "AverageCost", "SellableValue", "DamagedQuantity", "DamagedValue", "QuarantinedQuantity", "QuarantinedValue", "WrittenOffQuantity", "WrittenOffValue", "CostKnown" };
        var rows = result.Data!.Rows.Select(r => (IEnumerable<string?>)new string?[] {
            r.Sku, r.ProductName,
            r.SellableQuantity.ToString("0.###", inv), r.AverageCost?.ToString("0.00", inv), r.SellableValue?.ToString("0.00", inv),
            r.DamagedQuantity.ToString("0.###", inv), r.DamagedValue?.ToString("0.00", inv),
            r.QuarantinedQuantity.ToString("0.###", inv), r.QuarantinedValue?.ToString("0.00", inv),
            r.WrittenOffQuantity.ToString("0.###", inv), r.WrittenOffValue?.ToString("0.00", inv),
            r.CostKnown ? "Yes" : "No" });
        var csv = CsvExporter.BuildCsv(headers, rows, new HashSet<int> { 0 });
        return File(CsvExporter.ToUtf8Bytes(csv), "text/csv", "inventory-valuation.csv");
    }


    // Margin Report (C4 Phase F)
/// <summary>
/// Tax-exclusive margin report using original sale-time cost snapshots.
/// Business-date attribution follows the configured business-day cutoff.
/// Exchanges and records with incomplete historical snapshots are disclosed.
/// </summary>
[HttpGet("margin")]
public async Task<IActionResult> GetMarginReport(
    [FromQuery] string fromDate,
    [FromQuery] string toDate,
    [FromQuery] string format = "json",
    CancellationToken ct = default)
{
    if (!DateOnly.TryParse(fromDate, out var from))
        return BadRequest("Invalid fromDate. Use yyyy-MM-dd format.");

    if (!DateOnly.TryParse(toDate, out var to))
        return BadRequest("Invalid toDate. Use yyyy-MM-dd format.");

    if (from > to)
        return BadRequest("fromDate must not be later than toDate.");

    if (format != "json" && format != "csv")
        return BadRequest("format must be json or csv.");

    var result = await _sender.Send(new GetMarginReport_Query(from, to), ct);

    if (!result.IsSuccess)
        return BadRequest(result.Error);

    if (format == "json")
        return Ok(result.Data);

    var data = result.Data!;
    var inv = System.Globalization.CultureInfo.InvariantCulture;

    var headers = new[]
    {
        "FromDate", "ToDate", "NetTaxableRevenue",
        "KnownCostTaxableRevenue", "KnownCostOfGoodsSold",
        "KnownCostMargin", "TotalMargin",
        "UnknownCostLineCount", "UnknownTaxableReturnLineCount",
        "ExcludedExchangeCount", "Basis", "ExchangeNote"
    };

    var rows = new[]
    {
        (IEnumerable<string?>)new string?[]
        {
            data.FromDate.ToString("yyyy-MM-dd"),
            data.ToDate.ToString("yyyy-MM-dd"),
            data.NetTaxableRevenue?.ToString("0.00", inv),
            data.KnownCostTaxableRevenue.ToString("0.00", inv),
            data.KnownCostOfGoodsSold.ToString("0.00", inv),
            data.KnownCostMargin.ToString("0.00", inv),
            data.TotalMargin?.ToString("0.00", inv),
            data.UnknownCostLineCount.ToString(inv),
            data.UnknownTaxableReturnLineCount.ToString(inv),
            data.ExcludedExchangeCount.ToString(inv),
            data.Basis,
            data.ExchangeNote
        }
    };

    var csv = CsvExporter.BuildCsv(headers, rows, new HashSet<int>());

    return File(
        CsvExporter.ToUtf8Bytes(csv),
        "text/csv",
        $"margin_{from:yyyy-MM-dd}_{to:yyyy-MM-dd}.csv");
}
}