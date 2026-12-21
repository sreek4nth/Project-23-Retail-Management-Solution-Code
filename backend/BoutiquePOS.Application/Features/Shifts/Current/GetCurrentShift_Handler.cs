using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Shifts.Current;

/// <summary>
/// C4 P0-6: the caller's open shift, so the till can tell a cashier to open one
/// before taking cash. Returns Data = null when the caller has no open shift.
/// Expected cash is deliberately not returned: the close count is blind and the
/// variance is shown only after the count is submitted.
/// </summary>
public class GetCurrentShift_Query : IRequest<Result<CurrentShift_Response?>> { }

public class CurrentShift_Response
{
    public Guid        ShiftId      { get; set; }
    public Guid        StoreId      { get; set; }
    // W2 slice 2a: the shop and counter the shift was opened at (null before shops were used).
    public Guid?       ShopId       { get; set; }
    public string?     ShopName     { get; set; }
    public Guid?       CounterId    { get; set; }
    public string?     CounterName  { get; set; }
    public DateTime    OpenedAt     { get; set; }
    public DateOnly    BusinessDate { get; set; }
    public decimal     OpeningFloat { get; set; }
    public ShiftStatus Status       { get; set; }
}

public class GetCurrentShift_Handler
    : IRequestHandler<GetCurrentShift_Query, Result<CurrentShift_Response?>>
{
    private readonly IAppDbContext       _db;
    private readonly ITenantContext      _tenant;
    private readonly ICurrentUserContext _user;

    public GetCurrentShift_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<CurrentShift_Response?>> Handle(
        GetCurrentShift_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        var shift = await _db.Shifts
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId
                     && s.CashierUserId == _user.UserId
                     && s.Status == ShiftStatus.Open)
            .Select(s => new CurrentShift_Response
            {
                ShiftId      = s.Id,
                StoreId      = s.StoreId,
                ShopId       = s.ShopId,
                CounterId    = s.CounterId,
                OpenedAt     = s.OpenedAt,
                BusinessDate = s.BusinessDate,
                OpeningFloat = s.OpeningFloat,
                Status       = s.Status,
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (shift?.ShopId is not null)
        {
            shift.ShopName = await _db.Shops.AsNoTracking()
                .Where(x => x.Id == shift.ShopId && x.TenantId == tenantId)
                .Select(x => x.Code + " – " + x.Name)
                .FirstOrDefaultAsync(cancellationToken);
            shift.CounterName = await _db.Counters.AsNoTracking()
                .Where(x => x.Id == shift.CounterId && x.TenantId == tenantId)
                .Select(x => x.Code + " – " + x.Name)
                .FirstOrDefaultAsync(cancellationToken);
        }

        return Result<CurrentShift_Response?>.Success(shift);
    }
}
