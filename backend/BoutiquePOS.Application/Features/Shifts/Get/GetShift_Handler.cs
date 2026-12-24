using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Reconciliation.Daily;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Shifts.Get;

public class GetShift_Query : IRequest<Result<GetShift_Response>>
{
    public Guid ShiftId { get; set; }
}

public class GetShift_Response
{
    public Guid Id { get; set; }
    public Guid StoreId { get; set; }
    public Guid CashierUserId { get; set; }
    public string CashierName { get; set; } = string.Empty;
    public DateTime OpenedAt { get; set; }
    public Guid OpenedByUserId { get; set; }
    public decimal OpeningFloat { get; set; }
    public DateOnly BusinessDate { get; set; }
    public ShiftStatus Status { get; set; }
    public DateTime? ClosedAt { get; set; }
    public Guid? ClosedByUserId { get; set; }
    public decimal ExpectedCash { get; set; }
    public ShiftCloseDto? CurrentClose { get; set; }
    public List<CashMovementDto> CashMovements { get; set; } = new();
    public DateTime? ReopenedAt { get; set; }
    public Guid? ReopenedByUserId { get; set; }
    public string? ReopenReason { get; set; }
}

public class ShiftCloseDto
{
    public Guid Id { get; set; }
    public int Version { get; set; }
    public decimal ExpectedCash { get; set; }
    public decimal CountedCash { get; set; }
    public decimal Variance { get; set; }
    public string? VarianceReason { get; set; }
    public string BusinessDatesTouched { get; set; } = string.Empty;
    public DateTime ClosedAt { get; set; }
    public Guid ClosedByUserId { get; set; }
}

public class CashMovementDto
{
    public Guid Id { get; set; }
    public CashMovementType Type { get; set; }
    public CashMovementReason Reason { get; set; }
    public decimal Amount { get; set; }
    public string? ReasonDetail { get; set; }
    public DateOnly BusinessDate { get; set; }
    public DateTime OccurredAt { get; set; }
    public Guid RecordedByUserId { get; set; }
}

public class GetShift_Handler : IRequestHandler<GetShift_Query, Result<GetShift_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IDailyReconciliationService _reconciliation;

    public GetShift_Handler(
        IAppDbContext db,
        ITenantContext tenant,
        ICurrentUserContext user,
        IDailyReconciliationService reconciliation)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
        _reconciliation = reconciliation;
    }

    public async Task<Result<GetShift_Response>> Handle(
        GetShift_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        var shift = await _db.Shifts
            .FirstOrDefaultAsync(s => s.Id == request.ShiftId && s.TenantId == tenantId, cancellationToken);

        if (shift is null)
            return Result<GetShift_Response>.Failure("Shift not found.");

        // Read authorization: cashiers may only inspect their own shifts
        if (_user.Role == "Cashier" && shift.CashierUserId != _user.UserId)
            return Result<GetShift_Response>.Failure("Unauthorized to view this shift.");

        // W6-0b (GAP-W5-001): another person's shift only inside the user's shops.
        if (shift.CashierUserId != _user.UserId
            && !await LegacyReportScope.RecordAllowedAsync(_db, tenantId, _user, shift.ShopId, cancellationToken))
            return Result<GetShift_Response>.Failure("This shift is outside your shops.", LegacyReportScope.OutsideYourShops);

        var cashier = await _db.Users
            .FirstOrDefaultAsync(u => u.Id == shift.CashierUserId, cancellationToken);
        var cashierName = cashier?.FullName ?? "Unknown";

        ShiftCloseDto? closeDto = null;
        decimal expectedCash;

        if (shift.CurrentCloseId.HasValue)
        {
            var close = await _db.ShiftCloses
                .FirstOrDefaultAsync(c => c.Id == shift.CurrentCloseId.Value, cancellationToken);
            if (close is not null)
            {
                closeDto = new ShiftCloseDto
                {
                    Id = close.Id,
                    Version = close.Version,
                    ExpectedCash = close.ExpectedCash,
                    CountedCash = close.CountedCash,
                    Variance = close.Variance,
                    VarianceReason = close.VarianceReason,
                    BusinessDatesTouched = close.BusinessDatesTouched,
                    ClosedAt = close.ClosedAt,
                    ClosedByUserId = close.ClosedByUserId,
                };
            }
        }

        if (shift.Status == ShiftStatus.Open)
        {
            expectedCash = await _reconciliation.ComputeExpectedCashAsync(shift.Id, cancellationToken);
        }
        else
        {
            expectedCash = closeDto?.ExpectedCash ?? 0m;
        }

        var movements = await _db.CashMovements
            .Where(m => m.ShiftId == shift.Id && m.TenantId == tenantId)
            .OrderBy(m => m.OccurredAt)
            .Select(m => new CashMovementDto
            {
                Id = m.Id,
                Type = m.Type,
                Reason = m.Reason,
                Amount = m.Amount,
                ReasonDetail = m.ReasonDetail,
                BusinessDate = m.BusinessDate,
                OccurredAt = m.OccurredAt,
                RecordedByUserId = m.RecordedByUserId,
            })
            .ToListAsync(cancellationToken);

        var response = new GetShift_Response
        {
            Id = shift.Id,
            StoreId = shift.StoreId,
            CashierUserId = shift.CashierUserId,
            CashierName = cashierName,
            OpenedAt = shift.OpenedAt,
            OpenedByUserId = shift.OpenedByUserId,
            OpeningFloat = shift.OpeningFloat,
            BusinessDate = shift.BusinessDate,
            Status = shift.Status,
            ClosedAt = shift.ClosedAt,
            ClosedByUserId = shift.ClosedByUserId,
            ExpectedCash = expectedCash,
            CurrentClose = closeDto,
            CashMovements = movements,
            ReopenedAt = shift.ReopenedAt,
            ReopenedByUserId = shift.ReopenedByUserId,
            ReopenReason = shift.ReopenReason,
        };

        return Result<GetShift_Response>.Success(response);
    }
}
