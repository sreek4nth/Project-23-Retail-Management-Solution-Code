// BoutiquePOS.Application/Features/Reports/Products/GetProductAnalytics_Query.cs
// Phase 6 — Top/slow products, category performance, variant performance.

using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Reports.Products;

public record GetProductAnalytics_Query(
    DateOnly FromDate,
    DateOnly ToDate,
    int      TopN = 10
) : IRequest<Result<ProductAnalyticsResponse>>;