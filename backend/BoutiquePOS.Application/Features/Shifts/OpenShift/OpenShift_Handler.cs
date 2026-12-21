using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Shifts;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Entities.Organization;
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

        // W2 slice 2a (GAP-W1-021): once the group has shops, a shift is opened at one active
        // shop and one of its active counters, and the cashier must hold Sell in that shop.
        // A manager opening for someone else must at least see the shop. Without shops the
        // C4 single-store behaviour is unchanged.
        Guid? shopId = null, counterId = null;
        if (await ShopScopeService.ShopsInUseAsync(_db, tenantId, cancellationToken))
        {
            if (request.ShopId is null || request.CounterId is null)
                return Result<OpenShift_Response>.Failure(
                    "Choose the shop and counter for this shift.", "shop_counter_required");

            var counter = await _db.Counters.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == request.CounterId && c.TenantId == tenantId, cancellationToken);
            if (counter is null || counter.ShopId != request.ShopId || !counter.IsActive)
                return Result<OpenShift_Response>.Failure(
                    "This counter is not an active counter of the chosen shop.", "invalid_counter");

            var cashierRole = await _db.Users.AsNoTracking()
                .Where(u => u.Id == cashierUserId && u.TenantId == tenantId)
                .Select(u => u.Role)
                .FirstAsync(cancellationToken);
            if (!await ShopScopeService.UserHasAsync(_db, tenantId, cashierUserId, cashierRole.ToString(),
                    request.ShopId.Value, ShopCapability.Sell, cancellationToken))
                return Result<OpenShift_Response>.Failure(
                    "The cashier does not have Sell access in this shop.", ShiftGuard.ShopAccessDeniedCode);

            if (cashierUserId != _user.UserId
                && !await ShopScopeService.UserHasAsync(_db, tenantId, _user.UserId, _user.Role,
                    request.ShopId.Value, ShopCapability.View, cancellationToken))
                return Result<OpenShift_Response>.Failure(
                    "You do not have access to this shop.", ShiftGuard.ShopAccessDeniedCode);

            shopId = request.ShopId;
            counterId = request.CounterId;
        }
        else if (request.ShopId is not null || request.CounterId is not null)
        {
            return Result<OpenShift_Response>.Failure(
                "No shops are set up yet, so a shift cannot be opened at a shop.", "invalid_counter");
        }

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
            ShopId           = shopId,
            CounterId        = counterId,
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
            $"Shift opened for cashier {shift.CashierUserId} at store {shift.StoreId}" +
            (shift.ShopId is null ? "" : $", shop {shift.ShopId}, counter {shift.CounterId}") +
            $". Business date {shift.BusinessDate}, float {shift.OpeningFloat}.",
            shift.Id, cancellationToken);

        return Result<OpenShift_Response>.Success(new OpenShift_Response
        {
            ShiftId       = shift.Id,
            StoreId       = shift.StoreId,
            ShopId        = shift.ShopId,
            CounterId     = shift.CounterId,
            CashierUserId = shift.CashierUserId,
            OpenedAt      = shift.OpenedAt,
            BusinessDate  = shift.BusinessDate,
            OpeningFloat  = shift.OpeningFloat,
            Status        = shift.Status,
        });
    }
}