using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Reports.SupplierPayables;

// Ageing is measured as of the moment the report runs (UTC now).
public record GetSupplierPayablesReport_Query() : IRequest<Result<SupplierPayablesReportResponse>>;