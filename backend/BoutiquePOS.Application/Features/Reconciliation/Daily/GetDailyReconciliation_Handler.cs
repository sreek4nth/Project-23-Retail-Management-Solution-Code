using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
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
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetDailyReconciliation_Handler(IDailyReconciliationService service, IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _service = service;
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<DailyReconciliationReport>> Handle(
        GetDailyReconciliation_Query request, CancellationToken cancellationToken)
    {
        if (request.StoreId == Guid.Empty)
            return Result<DailyReconciliationReport>.Failure("StoreId is required.");

        // W5.1-0a (GAP-W5-001): the C4 daily reconciliation adds up every shop of the business (its records
        // are not split by shop). Only a user who can see every shop may open it; a shop user uses the DayBook.
        if (!await LegacyReportScope.WholeBusinessAllowedAsync(_db, _tenant.TenantId, _user, cancellationToken))
            return Result<DailyReconciliationReport>.Failure(
                LegacyReportScope.WholeBusinessOnly + " Use the DayBook for your shop.", LegacyReportScope.OutsideYourShops);

        var report = await _service.GetDailyReconciliationAsync(
            request.BusinessDate, request.StoreId, cancellationToken);

        return Result<DailyReconciliationReport>.Success(report);
    }
}
