using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Shifts;
using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Shifts.RecordCashMovement;

public class RecordCashMovement_Handler
    : IRequestHandler<RecordCashMovement_Command, Result<RecordCashMovement_Response>>
{
    private readonly IAppDbContext       _db;
    private readonly ITenantContext      _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService    _audit;

    public RecordCashMovement_Handler(
        IAppDbContext db, ITenantContext tenant,
        ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<RecordCashMovement_Response>> Handle(
        RecordCashMovement_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        // C4 corrective (30 Nov 2026): this handler previously read the shift
        // with no lock and no ownership check - any Cashier-tier user in the
        // tenant could post a cash movement against any open shift, and the
        // unlocked read meant it could also land after CloseShift's
        // ComputeExpectedCashAsync snapshot but before the close commits,
        // producing a variance nobody can explain. Both are fixed the same
        // way CloseShift already locks: open our own transaction (unless
        // already inside one) and FOR SHARE the shift row via ShiftGuard, so
        // a concurrent close's FOR UPDATE and this FOR SHARE serialize
        // against each other instead of racing.
        await using var tx = _db.Database.CurrentTransaction is null
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;

        var shift = await ShiftGuard.FindByIdAsync(_db, tenantId, request.ShiftId, cancellationToken);
        if (shift is null)
            return Result<RecordCashMovement_Response>.Failure("Shift not found.");

        if (shift.CashierUserId != _user.UserId && !RoleNames.IsManagerOrAbove(_user.Role))
            return Result<RecordCashMovement_Response>.Failure(
                "Cashiers can only record cash movements against their own shift.",
                "cash_movement_forbidden");

        // W6-0b (GAP-W5-001): a manager records cash on another person's shift only in the manager's shops.
        if (shift.CashierUserId != _user.UserId
            && !await LegacyReportScope.RecordAllowedAsync(_db, tenantId, _user, shift.ShopId, cancellationToken))
            return Result<RecordCashMovement_Response>.Failure("This shift is outside your shops.", LegacyReportScope.OutsideYourShops);

        if (shift.Status != ShiftStatus.Open)
            return Result<RecordCashMovement_Response>.Failure(
                "Shift is closed; no further cash movements can be recorded.");

        // W5 slice 1: a commission payout is posted only by the painter payout (with its ledger row).
        if (request.Reason == CashMovementReason.CommissionPayout)
            return Result<RecordCashMovement_Response>.Failure(
                "Pay a painter from the Painters screen, not as a cash movement.");

        if (request.Reason == CashMovementReason.Other
            && string.IsNullOrWhiteSpace(request.ReasonDetail))
            return Result<RecordCashMovement_Response>.Failure(
                "Reason detail is required when reason is Other.");

        if (request.Amount <= 0)
            return Result<RecordCashMovement_Response>.Failure(
                "Amount must be greater than zero.");

        var config = await _db.ShopConfigurations
            .FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken);
        config ??= new ShopConfiguration();

        var businessDate = BusinessDayResolver.GetBusinessDate(request.OccurredAt, config);

        var movement = new CashMovement
        {
            TenantId         = tenantId,
            ShiftId          = shift.Id,
            Type             = request.Type,
            Reason           = request.Reason,
            Amount           = request.Amount,
            ReasonDetail     = request.ReasonDetail?.Trim(),
            BusinessDate     = businessDate,
            OccurredAt       = request.OccurredAt,
            RecordedByUserId = _user.UserId,
            CreatedAt        = DateTime.UtcNow,
        };

        _db.CashMovements.Add(movement);

        // A02-F02 (01 Dec 2026): stage the audit entry on this same DbContext via
        // LogInTransaction (not LogAsync) BEFORE SaveChangesAsync, so the
        // CashMovement and its audit record commit atomically. See the matching
        // CloseShift_Handler change for the full rationale.
        _audit.LogInTransaction(
            AuditAction.CashMovementRecorded,
            "CashMovement",
            $"Cash movement {movement.Type} {movement.Amount} for shift {movement.ShiftId}. Reason {movement.Reason}.",
            movement.Id);

        await _db.SaveChangesAsync(cancellationToken);
        if (tx is not null) await tx.CommitAsync(cancellationToken);

        return Result<RecordCashMovement_Response>.Success(new RecordCashMovement_Response
        {
            CashMovementId   = movement.Id,
            ShiftId          = movement.ShiftId,
            Type             = movement.Type,
            Reason           = movement.Reason,
            Amount           = movement.Amount,
            ReasonDetail     = movement.ReasonDetail,
            BusinessDate     = movement.BusinessDate,
            OccurredAt       = movement.OccurredAt,
            RecordedByUserId = movement.RecordedByUserId,
        });
    }
}