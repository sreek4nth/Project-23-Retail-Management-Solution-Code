using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Shifts.Reopen;

public class ReopenShift_Handler
    : IRequestHandler<ReopenShift_Command, Result<ReopenShift_Response>>
{
    private readonly IAppDbContext       _db;
    private readonly ITenantContext      _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService    _audit;

    public ReopenShift_Handler(
        IAppDbContext db, ITenantContext tenant,
        ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<ReopenShift_Response>> Handle(
        ReopenShift_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var shift = await _db.Shifts
            .FirstOrDefaultAsync(s => s.Id == request.ShiftId && s.TenantId == tenantId, cancellationToken);
        if (shift is null)
            return Result<ReopenShift_Response>.Failure("Shift not found.");

        // W6-0b (GAP-W5-001): a manager reopens a shift only in the manager's shops.
        if (!await LegacyReportScope.RecordAllowedAsync(_db, tenantId, _user, shift.ShopId, cancellationToken))
            return Result<ReopenShift_Response>.Failure("This shift is outside your shops.", LegacyReportScope.OutsideYourShops);

        if (shift.Status != ShiftStatus.Closed)
            return Result<ReopenShift_Response>.Failure("Shift is not closed; reopen applies only to a closed shift.");

        // C4 P0-6: one open shift per cashier. Reopening an old shift while the
        // cashier already has a newer open shift would split cash between two
        // drawers (and violate uq_shifts_open_per_cashier).
        var otherOpen = await _db.Shifts.AnyAsync(
            s => s.TenantId == tenantId
              && s.CashierUserId == shift.CashierUserId
              && s.Status == ShiftStatus.Open
              && s.Id != shift.Id,
            cancellationToken);
        if (otherOpen)
            return Result<ReopenShift_Response>.Failure(
                "This cashier already has an open shift. Close it before reopening an earlier shift.",
                "shift_already_open");

        if (request.ReopenApprovalTokenId == Guid.Empty)
            return Result<ReopenShift_Response>.Failure("Manager approval token is required to reopen a shift.");

        var token = await _db.ApprovalTokens
            .FirstOrDefaultAsync(t => t.Id == request.ReopenApprovalTokenId && t.TenantId == tenantId,
                cancellationToken);
        if (token is null)
            return Result<ReopenShift_Response>.Failure("Approval token not found.");
        if (token.Purpose != ApprovalPurpose.ShiftReopen)
            return Result<ReopenShift_Response>.Failure("Approval token has the wrong purpose.");
        if (token.ConsumedAt is not null)
            return Result<ReopenShift_Response>.Failure("Approval token has already been consumed.");
        if (token.ExpiresAt <= DateTime.UtcNow)
            return Result<ReopenShift_Response>.Failure("Approval token has expired.");
        if (token.CashierUserId != _user.UserId)
            return Result<ReopenShift_Response>.Failure("Approval token belongs to a different cashier.");

        var expectedHash = ApprovalPayloadHasher.ComputeShiftReopenHash(shift.Id, request.Reason);
        if (!string.Equals(expectedHash, token.ApprovedPayloadHash, StringComparison.OrdinalIgnoreCase))
            return Result<ReopenShift_Response>.Failure("Approval token payload does not match this reopen.");
        // State transition: reopen. CurrentCloseId is intentionally NOT cleared;
        // the superseded close is preserved and the next CloseShift will set
        // SupersedesCloseId = CurrentCloseId and advance the pointer.
        var reopenedAt = DateTime.UtcNow;

        shift.Status              = ShiftStatus.Open;
        shift.ClosedAt            = null;
        shift.ClosedByUserId      = null;
        shift.ReopenedAt          = reopenedAt;
        shift.ReopenedByUserId    = _user.UserId;
        shift.ReopenReason        = request.Reason.Trim();
        shift.ReopenApprovalTokenId = token.Id;
        shift.UpdatedAt           = reopenedAt;

        token.ConsumedAt          = reopenedAt;
        token.ReferenceEntityType = "Shift";
        token.ReferenceEntityId   = shift.Id;

        await _db.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(
            AuditAction.ShiftReopened,
            "Shift",
            $"Shift {shift.Id} reopened. Reason: {shift.ReopenReason}.",
            shift.Id, cancellationToken);

        return Result<ReopenShift_Response>.Success(new ReopenShift_Response
        {
            ShiftId    = shift.Id,
            Status     = shift.Status,
            ReopenedAt = reopenedAt,
        });
    }
}