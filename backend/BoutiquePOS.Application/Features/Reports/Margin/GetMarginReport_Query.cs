using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Reports.Margin;

public record GetMarginReport_Query(
    DateOnly FromDate,
    DateOnly ToDate
) : IRequest<Result<MarginReportResponse>>;
