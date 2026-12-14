using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Reports.Tax;

// Range is in BUSINESS dates (DEC-08 cutoff), not UTC calendar dates.
public record GetTaxHsnReport_Query(
    DateOnly FromDate,
    DateOnly ToDate
) : IRequest<Result<TaxHsnReportResponse>>;