using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Reconciliation.Daily;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Shifts.Close;

public class CloseShift_Handler
    : IRequestHandler<CloseShift_Command, Result<CloseShift_Response>>
{
    private readonly IAppDbContext               _db;
    private readonly ITenantContext              _tenant;
    private readonly ICurrentUserContext         _user;
    private readonly IAuditLogService            _audit;
    private readonly IDailyReconciliationService _reconciliation;

    public CloseShift_Handler(
        IAppDbContext db, ITenantContext tenant, ICurrentUserContext user,
        IAuditLogService audit, IDailyReconciliationService reconciliation)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit; _reconciliation = reconciliation;
    }

    public async Task<Result<CloseShift_Response>> Handle(
        CloseShift_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        // C4 P0-6: lock the shift row FOR UPDATE for the whole close. Cash postings
        // hold FOR SHARE on the same row (ShiftGuard), so the close waits for any
        // in-flight posting to commit and no posting can attach to this shift
        // between computing ExpectedCash and marking it Closed.
        await using var tx = _db.Database.CurrentTransaction is null
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;

        var shift = await _db.Shifts
            .FromSqlRaw("SELECT * FROM shifts WHERE \"Id\" = {0} AND \"TenantId\" = {1} FOR UPDATE",
                request.ShiftId, tenantId)
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(cancellationToken);
        if (shift is null)
            return Result<CloseShift_Response>.Failure("Shift not found.");

        // C4 corrective (30 Nov 2026): the policy on this endpoint only requires
        // Cashier-tier-or-above in the tenant - it does not mean "this shift's
        // own cashier". Without this check any cashier who knows another
        // cashier's shiftId could count and close their drawer. Mirrors the
        // same cashier-vs-manager-override check OpenShift_Handler already
        // applies when opening a shift for someone else.
        if (shift.CashierUserId != _user.UserId && !RoleNames.IsManagerOrAbove(_user.Role))
            return Result<CloseShift_Response>.Failure(
                "Cashiers can only close their own shift.", "shift_close_forbidden");

        // W6-0b (GAP-W5-001): a manager closes another person's shift only in the manager's shops.
        if (shift.CashierUserId != _user.UserId
            && !await LegacyReportScope.RecordAllowedAsync(_db, tenantId, _user, shift.ShopId, cancellationToken))
            return Result<CloseShift_Response>.Failure("This shift is outside your shops.", LegacyReportScope.OutsideYourShops);

        if (shift.Status != ShiftStatus.Open)
            return Result<CloseShift_Response>.Failure("Shift is already closed.");

        // W4 slice 5 (CTL-04): note-by-note count. Required only when the shop's setting says so (default optional).
        List<BoutiquePOS.Application.Common.Shifts.DenominationCount>? denominations = null;
        if (request.Denominations is { Count: > 0 })
        {
            var (lines, countError) = BoutiquePOS.Application.Common.Shifts.CashCount.Check(request.Denominations, request.CountedCash);
            if (countError is not null)
                return Result<CloseShift_Response>.Failure(countError, "denomination_mismatch");
            denominations = lines;
        }
        else if (await BoutiquePOS.Application.Features.Settings.ShopSettings.ValueAsync(
                     _db, tenantId, shift.ShopId, "cash.denomination_count", cancellationToken) == "required")
        {
            return Result<CloseShift_Response>.Failure(
                "Enter the number of each note and coin you counted.", "denominations_required");
        }

        var expectedCash = await _reconciliation.ComputeExpectedCashAsync(shift.Id, cancellationToken);
        var countedCash  = request.CountedCash;
        var variance     = countedCash - expectedCash;

        if (variance != 0m && string.IsNullOrWhiteSpace(request.VarianceReason))
            return Result<CloseShift_Response>.Failure(
                "Variance reason is required when counted cash differs from expected cash.",
                "variance_reason_required");

        var config = await _db.ShopConfigurations
            .FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken);
        config ??= new ShopConfiguration();

        var needsToken = Math.Abs(variance) > config.CashierCashVarianceLimit;
        if (needsToken)
        {
            if (request.VarianceApprovalTokenId is null)
                return Result<CloseShift_Response>.Failure(
                    "Manager approval is required for a variance above the cashier limit.",
                    "variance_approval_required");

            var token = await _db.ApprovalTokens
                .FirstOrDefaultAsync(t => t.Id == request.VarianceApprovalTokenId && t.TenantId == tenantId,
                    cancellationToken);
            if (token is null)
                return Result<CloseShift_Response>.Failure("Approval token not found.");
            if (token.Purpose != ApprovalPurpose.CashVarianceException)
                return Result<CloseShift_Response>.Failure("Approval token has the wrong purpose.");
            if (token.ConsumedAt is not null)
                return Result<CloseShift_Response>.Failure("Approval token has already been consumed.");
            if (token.ExpiresAt <= DateTime.UtcNow)
                return Result<CloseShift_Response>.Failure("Approval token has expired.");
            if (token.CashierUserId != _user.UserId)
                return Result<CloseShift_Response>.Failure("Approval token belongs to a different cashier.");

            var expectedHash = ApprovalPayloadHasher.ComputeCashVarianceHash(
                shift.Id, expectedCash, countedCash, variance, request.VarianceReason);
            if (!string.Equals(expectedHash, token.ApprovedPayloadHash, StringComparison.OrdinalIgnoreCase))
                return Result<CloseShift_Response>.Failure("Approval token payload does not match this close.");
        }
        // Business dates the shift touched: its own BusinessDate plus the
        // distinct dates of its cash movements, sorted ISO, comma-separated.
        var movementDates = await _db.CashMovements
            .Where(m => m.TenantId == tenantId && m.ShiftId == shift.Id)
            .Select(m => m.BusinessDate)
            .Distinct()
            .ToListAsync(cancellationToken);

        var touched = movementDates.Append(shift.BusinessDate).Distinct().OrderBy(d => d).ToList();
        var businessDatesTouched = string.Join(",", touched.Select(d => d.ToString("yyyy-MM-dd")));

        // Next version for this shift.
        var maxVersion = await _db.ShiftCloses
            .Where(sc => sc.TenantId == tenantId && sc.ShiftId == shift.Id)
            .Select(sc => (int?)sc.Version)
            .MaxAsync(cancellationToken) ?? 0;
        var nextVersion = maxVersion + 1;

        var close = new ShiftClose
        {
            TenantId              = tenantId,
            ShiftId               = shift.Id,
            Version               = nextVersion,
            ExpectedCash          = expectedCash,
            CountedCash           = countedCash,
            Variance              = variance,
            VarianceReason        = request.VarianceReason?.Trim(),
            VarianceApprovalTokenId = needsToken ? request.VarianceApprovalTokenId : null,
            BusinessDatesTouched  = businessDatesTouched,
            ClosedAt              = DateTime.UtcNow,
            ClosedByUserId        = _user.UserId,
            SupersedesCloseId     = shift.CurrentCloseId,
            DenominationsJson     = denominations is null ? null : BoutiquePOS.Application.Common.Shifts.CashCount.ToJson(denominations),
            CreatedAt             = DateTime.UtcNow,
        };
        _db.ShiftCloses.Add(close);

        shift.CurrentCloseId = close.Id;
        shift.Status         = ShiftStatus.Closed;
        shift.ClosedAt       = close.ClosedAt;
        shift.ClosedByUserId = _user.UserId;
        shift.UpdatedAt      = DateTime.UtcNow;

        if (needsToken)
        {
            var token = await _db.ApprovalTokens
                .FirstAsync(t => t.Id == request.VarianceApprovalTokenId && t.TenantId == tenantId,
                    cancellationToken);
            token.ConsumedAt          = DateTime.UtcNow;
            token.ReferenceEntityType = "ShiftClose";
            token.ReferenceEntityId   = close.Id;
        }

        // A02-F02 (01 Dec 2026): stage the audit entry on this same DbContext via
        // LogInTransaction (not LogAsync) BEFORE SaveChangesAsync, so the ShiftClose
        // and its audit record commit atomically. LogAsync did its own separate
        // SaveChangesAsync after this transaction already committed, and swallowed
        // any exception - a failed audit write was silently lost while the shift
        // close had already taken effect.
        _audit.LogInTransaction(
            AuditAction.ShiftClosed,
            "ShiftClose",
            $"Shift {shift.Id} closed v{close.Version}. Expected {expectedCash}, counted {countedCash}, variance {variance}.",
            close.Id);

        await _db.SaveChangesAsync(cancellationToken);
        if (tx is not null) await tx.CommitAsync(cancellationToken);

        return Result<CloseShift_Response>.Success(new CloseShift_Response
        {
            ShiftCloseId         = close.Id,
            Version              = close.Version,
            ExpectedCash         = close.ExpectedCash,
            CountedCash          = close.CountedCash,
            Variance             = close.Variance,
            BusinessDatesTouched = close.BusinessDatesTouched,
            Denominations        = denominations,
        });
    }
}