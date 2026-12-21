using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Returns.GetReturnHistory;

// ── Query ─────────────────────────────────────────────────────────────────────

public class GetReturnHistory_Query : IRequest<Result<GetReturnHistory_Response>>
{
    public DateTime? FromDate { get; set; }
    public DateTime? ToDate { get; set; }
    public string? InvoiceNumber { get; set; }
    public ReturnStatus? Status { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

// ── Response shapes ───────────────────────────────────────────────────────────

public class ReturnSummary
{
    public Guid SaleReturnId { get; set; }
    public Guid OriginalSaleId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime ReturnDate { get; set; }
    public ReturnStatus Status { get; set; }
    public bool IsExchange { get; set; }
    public decimal TotalRefundableAmount { get; set; }
    /// <summary>C4 P1-E: sum of Confirmed refunds only - money actually out. Null when no refund attempt exists yet.</summary>
    public decimal? RefundedAmount { get; set; }
    /// <summary>C4 P1-E: true when a UPI refund here is recorded but not yet confirmed or failed - don't show it as refunded.</summary>
    public bool HasPendingConfirmation { get; set; }
    public string? RefundMode { get; set; }
    public string ReturnReason { get; set; } = string.Empty;
    public int ItemCount { get; set; }
}

public class GetReturnHistory_Response
{
    public List<ReturnSummary> Returns { get; set; } = new();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalPages { get; set; }
}

// ── Handler ───────────────────────────────────────────────────────────────────

public class GetReturnHistory_Handler
    : IRequestHandler<GetReturnHistory_Query, Result<GetReturnHistory_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext? _user;

    public GetReturnHistory_Handler(IAppDbContext context, ITenantContext tenantContext, ICurrentUserContext? user = null)
    {
        _context = context;
        _tenantContext = tenantContext;
        _user = user;
    }

    public async Task<Result<GetReturnHistory_Response>> Handle(
        GetReturnHistory_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;
        var pageSize = Math.Clamp(request.PageSize, 1, 100);
        var page     = Math.Max(request.Page, 1);

        var query = _context.SaleReturns
            .Include(r => r.OriginalSale).ThenInclude(s => s.Invoice)
            .Include(r => r.Items)
            .Include(r => r.RefundTransactions)
            .Include(r => r.ExchangeTransaction)
            .Where(r => r.TenantId == tenantId)
            .AsQueryable();

        // W2 slice 2a: staff list only returns of their shops (and returns made before shops were used).
        if (_user is not null)
        {
            var visible = await BoutiquePOS.Application.Features.Organization.ShopScopeService.VisibleShopIdsAsync(
                _context, tenantId, _user.UserId, _user.Role, cancellationToken);
            if (visible is not null)
            {
                var visibleIds = visible.ToList();
                query = query.Where(r => r.ShopId == null || visibleIds.Contains(r.ShopId.Value));
            }
        }

        // Optional filters
        if (request.FromDate.HasValue)
            query = query.Where(r => r.ReturnDate >= request.FromDate.Value);

        if (request.ToDate.HasValue)
            query = query.Where(r => r.ReturnDate <= request.ToDate.Value.AddDays(1).AddTicks(-1));

        if (request.Status.HasValue)
            query = query.Where(r => r.Status == request.Status.Value);

        if (!string.IsNullOrWhiteSpace(request.InvoiceNumber))
            query = query.Where(r => r.OriginalSale.Invoice != null &&
                                     r.OriginalSale.Invoice.InvoiceNumber
                                      .Contains(request.InvoiceNumber.Trim()));

        var totalCount = await query.CountAsync(cancellationToken);

        var returns = await query
            .OrderByDescending(r => r.ReturnDate)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var summaries = returns.Select(r => new ReturnSummary
        {
            SaleReturnId          = r.Id,
            OriginalSaleId        = r.OriginalSaleId,
            InvoiceNumber         = r.OriginalSale.Invoice?.InvoiceNumber ?? string.Empty,
            ReturnDate            = r.ReturnDate,
            Status                = r.Status,
            IsExchange            = r.ExchangeTransaction is not null,
            TotalRefundableAmount = r.TotalRefundableAmount,
            // C4 P0-3: a return may have several refunds (one per reservation).
            // C4 P1-E: RefundedAmount counts only Confirmed refunds - a recorded-but-
            // PendingConfirmation UPI amount is not "refunded" until a manager verifies it.
            RefundedAmount        = r.RefundTransactions.Count == 0
                                        ? null
                                        : r.RefundTransactions
                                            .Where(t => t.ConfirmationStatus == RefundConfirmationStatus.Confirmed)
                                            .Sum(t => t.RefundAmount),
            HasPendingConfirmation = r.RefundTransactions.Any(t => t.ConfirmationStatus == RefundConfirmationStatus.PendingConfirmation),
            RefundMode            = r.RefundTransactions.Count == 0
                                        ? null
                                        : r.RefundTransactions.Select(t => t.RefundMode).Distinct().Count() == 1
                                            ? r.RefundTransactions.First().RefundMode.ToString()
                                            : "Mixed",
            ReturnReason          = r.ReturnReason,
            ItemCount             = r.Items.Count
        }).ToList();

        return Result<GetReturnHistory_Response>.Success(new GetReturnHistory_Response
        {
            Returns    = summaries,
            TotalCount = totalCount,
            Page       = page,
            PageSize   = pageSize,
            TotalPages = (int)Math.Ceiling(totalCount / (double)pageSize)
        });
    }
}
