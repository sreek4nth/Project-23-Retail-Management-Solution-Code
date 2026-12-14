// BoutiquePOS.Application/Features/Reports/Sales/GetSalesReport_Query.cs
// Phase 6 — Date-range sales report query. Supports daily/weekly/monthly grouping.

using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Reports.Sales;

public record GetSalesReport_Query(
    DateOnly FromDate,
    DateOnly ToDate,
    string   GroupBy   // "Daily" | "Weekly" | "Monthly"
) : IRequest<Result<SalesReportResponse>>;