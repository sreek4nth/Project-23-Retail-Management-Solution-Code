using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Reports.CustomerBalances;

// Ageing is measured as of the moment the report runs (UTC now).
// W4 slice 1: optional legal entity; empty = consolidated (all entities, each row counted once).
public record GetCustomerBalancesReport_Query(Guid? LegalEntityId = null) : IRequest<Result<CustomerBalancesReportResponse>>;