// BoutiquePOS.Application/Features/Reports/Dashboard/GetDashboardSummary_Query.cs
// Phase 6 — Business Dashboard query (read-only, no new tables)

using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Reports.Dashboard;

public record GetDashboardSummary_Query : IRequest<Result<DashboardSummaryResponse>>;