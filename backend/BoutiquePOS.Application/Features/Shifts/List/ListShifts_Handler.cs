using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Shifts.List;

public class ListShifts_Query : IRequest<Result<ListShifts_Response>>
{
    public DateOnly? BusinessDate { get; set; }
    public Guid? StoreId { get; set; }
    public Guid? CashierUserId { get; set; }
    public ShiftStatus? Status { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public class ListShifts_Response
{
    public List<ShiftSummaryDto> Items { get; set; } = new();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public class ShiftSummaryDto
{
    public Guid Id { get; set; }
    public Guid StoreId { get; set; }
    public Guid CashierUserId { get; set; }
    public string CashierName { get; set; } = string.Empty;
    public DateTime OpenedAt { get; set; }
    public decimal OpeningFloat { get; set; }
    public DateOnly BusinessDate { get; set; }
    public ShiftStatus Status { get; set; }
    public DateTime? ClosedAt { get; set; }
    public decimal? CountedCash { get; set; }
    public decimal? ExpectedCash { get; set; }
    public decimal? Variance { get; set; }
    public int? CloseVersion { get; set; }
}

public class ListShifts_Handler : IRequestHandler<ListShifts_Query, Result<ListShifts_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public ListShifts_Handler(
        IAppDbContext db,
        ITenantContext tenant,
        ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<ListShifts_Response>> Handle(
        ListShifts_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        var query = _db.Shifts
            .Where(s => s.TenantId == tenantId);

        // Role-based visibility scoping: Cashier sees only their own shifts
        if (_user.Role == "Cashier")
        {
            query = query.Where(s => s.CashierUserId == _user.UserId);
        }
        else if (request.CashierUserId.HasValue)
        {
            query = query.Where(s => s.CashierUserId == request.CashierUserId.Value);
        }

        // W6-0b (GAP-W5-001): a manager limited to some shops sees only the shifts of those shops
        // (a shift opened before shops were used belongs to the main shop). Owners see every shop.
        if (_user.Role != "Cashier")
        {
            var scope = await LegacyReportScope.ForAsync(_db, tenantId, _user, cancellationToken);
            if (!scope.Everything)
            {
                var shopIds = scope.ShopIds.ToList();
                var unassigned = scope.IncludeUnassigned;
                query = query.Where(s => s.ShopId.HasValue ? shopIds.Contains(s.ShopId.Value) : unassigned);
            }
        }

        if (request.BusinessDate.HasValue)
        {
            query = query.Where(s => s.BusinessDate == request.BusinessDate.Value);
        }

        if (request.StoreId.HasValue)
        {
            query = query.Where(s => s.StoreId == request.StoreId.Value);
        }

        if (request.Status.HasValue)
        {
            query = query.Where(s => s.Status == request.Status.Value);
        }

        var totalCount = await query.CountAsync(cancellationToken);

        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 20 : (request.PageSize > 100 ? 100 : request.PageSize);

        var shifts = await query
            .OrderByDescending(s => s.OpenedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var cashierIds = shifts.Select(s => s.CashierUserId).Distinct().ToList();
        var cashiers = await _db.Users
            .Where(u => cashierIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);

        var closeIds = shifts.Where(s => s.CurrentCloseId.HasValue).Select(s => s.CurrentCloseId!.Value).Distinct().ToList();
        var closes = await _db.ShiftCloses
            .Where(c => closeIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, cancellationToken);

        var items = shifts.Select(s =>
        {
            ShiftClose? c = null;
            if (s.CurrentCloseId.HasValue)
            {
                closes.TryGetValue(s.CurrentCloseId.Value, out c);
            }

            return new ShiftSummaryDto
            {
                Id = s.Id,
                StoreId = s.StoreId,
                CashierUserId = s.CashierUserId,
                CashierName = cashiers.TryGetValue(s.CashierUserId, out var name) ? name : "Unknown",
                OpenedAt = s.OpenedAt,
                OpeningFloat = s.OpeningFloat,
                BusinessDate = s.BusinessDate,
                Status = s.Status,
                ClosedAt = s.ClosedAt,
                CountedCash = c?.CountedCash,
                ExpectedCash = c?.ExpectedCash,
                Variance = c?.Variance,
                CloseVersion = c?.Version,
            };
        }).ToList();

        return Result<ListShifts_Response>.Success(new ListShifts_Response
        {
            Items = items,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
        });
    }
}
