using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Reports.CustomerBalances;

// Ageing is measured as of the moment the report runs (UTC now).
public record GetCustomerBalancesReport_Query() : IRequest<Result<CustomerBalancesReportResponse>>;