// BoutiquePOS.Application/Features/Reports/Inventory/GetStockMovementSummary_Query.cs
// Phase 6 — Aggregated ledger view per variant for a date range.

using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Reports.Inventory;

public record GetStockMovementSummary_Query(
    DateOnly? FromDate,
    DateOnly? ToDate
) : IRequest<Result<StockMovementSummaryResponse>>;