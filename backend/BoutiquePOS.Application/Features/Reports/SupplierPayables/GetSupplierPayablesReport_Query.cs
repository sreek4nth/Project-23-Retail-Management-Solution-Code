using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Reports.SupplierPayables;

// Ageing is measured as of the moment the report runs (UTC now).
// W4 slice 1: optional legal entity; empty = consolidated (all entities, each row counted once).
public record GetSupplierPayablesReport_Query(Guid? LegalEntityId = null) : IRequest<Result<SupplierPayablesReportResponse>>;