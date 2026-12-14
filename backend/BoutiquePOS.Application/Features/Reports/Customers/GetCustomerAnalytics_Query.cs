// BoutiquePOS.Application/Features/Reports/Customers/GetCustomerAnalytics_Query.cs
// Phase 6 — Cross-customer aggregation for owner dashboard.

using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Reports.Customers;

public record GetCustomerAnalytics_Query(
    DateOnly FromDate,
    DateOnly ToDate,
    int      TopN = 10
) : IRequest<Result<CustomerAnalyticsResponse>>;