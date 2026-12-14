using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Reconciliation.Daily;

public class GetDailyReconciliation_Query : IRequest<Result<DailyReconciliationReport>>
{
    public DateOnly BusinessDate { get; set; }
    public Guid StoreId { get; set; }
}

public class GetDailyReconciliation_Handler
    : IRequestHandler<GetDailyReconciliation_Query, Result<DailyReconciliationReport>>
{
    private readonly IDailyReconciliationService _service;

    public GetDailyReconciliation_Handler(IDailyReconciliationService service)
    {
        _service = service;
    }

    public async Task<Result<DailyReconciliationReport>> Handle(
        GetDailyReconciliation_Query request, CancellationToken cancellationToken)
    {
        if (request.StoreId == Guid.Empty)
            return Result<DailyReconciliationReport>.Failure("StoreId is required.");

        var report = await _service.GetDailyReconciliationAsync(
            request.BusinessDate, request.StoreId, cancellationToken);

        return Result<DailyReconciliationReport>.Success(report);
    }
}
