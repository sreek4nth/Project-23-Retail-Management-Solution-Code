using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Reports.InventoryValuation;

// Point-in-time valuation as of now, from the stock read model.
public record GetInventoryValuationReport_Query() : IRequest<Result<InventoryValuationReportResponse>>;