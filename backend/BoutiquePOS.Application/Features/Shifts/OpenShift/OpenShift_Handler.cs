using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Shifts.OpenShift;

public class OpenShift_Handler
    : IRequestHandler<OpenShift_Command, Result<OpenShift_Response>>
{
    private readonly IAppDbContext       _db;
    private readonly ITenantContext      _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService    _audit;

    public OpenShift_Handler(
        IAppDbContext db, ITenantContext tenant,
        ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<OpenShift_Response>> Handle(
        OpenShift_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        // C4 P0-6: a cashier opens their own shift (cash is refused without one);
        // a manager/owner may open a shift for any active cashier. Empty
        // CashierUserId means "for me".
        var cashierUserId = request.CashierUserId == Guid.Empty ? _user.UserId : request.CashierUserId;
        if (cashierUserId != _user.UserId && !RoleNames.IsManagerOrAbove(_user.Role))
            return Result<OpenShift_Response>.Failure(
                "Cashiers can only open their own shift.", "shift_open_forbidden");

        var cashierOk = await _db.Users.AnyAsync(
            u => u.Id == cashierUserId
              && u.TenantId == tenantId
              && u.IsActive,
            cancellationToken);
        if (!cashierOk)
            return Result<OpenShift_Response>.Failure("Cashier not found or inactive.");

        // At most one open shift per cashier (one store per shop); the partial
        // unique index uq_shifts_open_per_cashier enforces the same in the DB.
        var alreadyOpen = await _db.Shifts.AnyAsync(
            s => s.TenantId == tenantId
              && s.CashierUserId == cashierUserId
              && s.Status == ShiftStatus.Open,
            cancellationToken);
        if (alreadyOpen)
            return Result<OpenShift_Response>.Failure(
                "An open shift already exists for this cashier.", "shift_already_open");

        var config = await _db.ShopConfigurations
            .FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken);
        if (config is null)
        {
            config = new ShopConfiguration { TenantId = tenantId, CreatedAt = DateTime.UtcNow };
            _db.ShopConfigurations.Add(config);
        }

        // C4 P0-6: one store per shop. The first shift pins the store; later
        // shifts must use it (or omit StoreId).
        if (config.StoreId is null)
        {
            config.StoreId = request.StoreId == Guid.Empty ? Guid.NewGuid() : request.StoreId;
            config.UpdatedAt = DateTime.UtcNow;
        }
        else if (request.StoreId != Guid.Empty && request.StoreId != config.StoreId)
        {
            return Result<OpenShift_Response>.Failure(
                "This shop has a single store; shifts must be opened at the shop's store.",
                "single_store");
        }
        var storeId = config.StoreId.Value;

        var openedAt = DateTime.UtcNow;
        var businessDate = BusinessDayResolver.GetBusinessDate(openedAt, config);

        var shift = new Shift
        {
            TenantId         = tenantId,
            StoreId          = storeId,
            CashierUserId    = cashierUserId,
            OpenedByUserId   = _user.UserId,
            OpenedAt         = openedAt,
            BusinessDate     = businessDate,
            OpeningFloat     = request.OpeningFloat,
            Status           = ShiftStatus.Open,
            CreatedAt        = openedAt,
        };

        _db.Shifts.Add(shift);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(
            AuditAction.ShiftOpened,
            "Shift",
            $"Shift opened for cashier {shift.CashierUserId} at store {shift.StoreId}. Business date {shift.BusinessDate}, float {shift.OpeningFloat}.",
            shift.Id, cancellationToken);

        return Result<OpenShift_Response>.Success(new OpenShift_Response
        {
            ShiftId       = shift.Id,
            StoreId       = shift.StoreId,
            CashierUserId = shift.CashierUserId,
            OpenedAt      = shift.OpenedAt,
            BusinessDate  = shift.BusinessDate,
            OpeningFloat  = shift.OpeningFloat,
            Status        = shift.Status,
        });
    }
}