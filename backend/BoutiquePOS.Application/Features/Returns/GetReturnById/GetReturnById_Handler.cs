using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Returns.GetReturnById;

// â”€â”€ Query â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

public class GetReturnById_Query : IRequest<Result<GetReturnById_Response>>
{
    public Guid ReturnId { get; set; }
}

// â”€â”€ Response shapes â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

public class ReturnItemDetail
{
    public Guid SaleReturnItemId { get; set; }
    public Guid ProductVariantId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public string? Size { get; set; }
    public string? Color { get; set; }
    public decimal ReturnQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal { get; set; }
    // C4 P0-1: allocated taxable/GST of the posted sale line (null for legacy rows).
    public decimal? TaxableAmount { get; set; }
    public decimal? GstAmount { get; set; }
}

public class ExchangeDetail
{
    public Guid ExchangeTransactionId { get; set; }
    public Guid ReplacementProductVariantId { get; set; }
    public string ReplacementSku { get; set; } = string.Empty;
    public string ReplacementProductName { get; set; } = string.Empty;
    public decimal ReplacementQuantity { get; set; }
    public decimal ReplacementUnitPrice { get; set; }
    public decimal DifferenceAmount { get; set; }

    /// <summary>
    /// C4 ADR 007 Step 4: true when this exchange was processed under the
    /// pre-rewrite handler (no linked replacement sale - stock moved with no
    /// GST, invoice, payment, or shift attribution on the replacement side).
    /// The UI must label these "legacy exchange" rather than show them as a
    /// fully-accounted modern exchange.
    /// </summary>
    public bool IsLegacyExchange { get; set; }
    public Guid? ReplacementSaleId { get; set; }
    public string? ReplacementInvoiceNumber { get; set; }
    public decimal? ExchangeCreditApplied { get; set; }
}

public class RefundDetail
{
    public Guid RefundTransactionId { get; set; }
    public PaymentMode RefundMode { get; set; }
    public decimal RefundAmount { get; set; }
    public string? ReferenceNumber { get; set; }
    public DateTime RefundedAt { get; set; }
    public Guid? RefundReservationId { get; set; }
    /// <summary>C4 P1-E: whether this refund is confirmed money-out. See RefundConfirmationStatus.</summary>
    public RefundConfirmationStatus ConfirmationStatus { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public Guid? ConfirmedByUserId { get; set; }
    public string? ConfirmationNote { get; set; }
}

/// <summary>C4 P0-3: one per returned line; the UI settles or resolves each.</summary>
public class ReservationDetail
{
    public Guid RefundReservationId { get; set; }
    public Guid SaleReturnItemId { get; set; }
    public decimal ReservedQuantity { get; set; }
    public decimal ReservedAmount { get; set; }
    public RefundReservationState State { get; set; }
    public DateTime ReservedAt { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public string? ResolutionReason { get; set; }
    public Guid? ResolvedByUserId { get; set; }
}

public class ReturnLedgerEntry
{
    public Guid ReturnLedgerId { get; set; }
    public Guid ProductVariantId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineRefundAmount { get; set; }
    public MovementType MovementType { get; set; }
    public Guid InventoryLedgerId { get; set; }
    public DateTime OccurredAt { get; set; }
}

public class GetReturnById_Response
{
    public Guid SaleReturnId { get; set; }
    public Guid OriginalSaleId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime ReturnDate { get; set; }
    public ReturnStatus Status { get; set; }
    public string ReturnReason { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public decimal TotalRefundableAmount { get; set; }
    /// <summary>W5.1-4 (F-47 display): part of the goods value that lowered what was still owed on the bill
    /// (customer ledger "SaleReturn" rows of this return). Not money back.</summary>
    public decimal DuesLowered { get; set; }
    /// <summary>W5.1-4: goods value less dues lowered - the most that can be paid back for this return.</summary>
    public decimal MoneyRefundable { get; set; }
    public bool IsExchange { get; set; }

    public List<ReturnItemDetail> Items { get; set; } = new();
    public ExchangeDetail? Exchange { get; set; }
    /// <summary>
    /// Legacy single-refund view, kept for older clients: the only refund, or the most
    /// recent one when several exist. New clients must use Refunds/Reservations.
    /// </summary>
    public RefundDetail? Refund { get; set; }
    public List<RefundDetail> Refunds { get; set; } = new();
    public List<ReservationDetail> Reservations { get; set; } = new();
    /// <summary>
    /// C4 A03 (2026-12-04): sum of CONFIRMED refunds actually paid back to the
    /// customer in cash/UPI/store credit - excludes ExchangeCredit, which never
    /// leaves the shop. "Money actually out," not "refunds recorded." See
    /// ExchangeCreditAppliedAmount for the credit portion.
    /// </summary>
    public decimal RefundedAmount { get; set; }
    /// <summary>
    /// C4 A03 (2026-12-04): sum of CONFIRMED refunds applied as exchange credit
    /// toward a replacement sale (RefundMode == ExchangeCredit). Reported
    /// separately from RefundedAmount - this value was never paid back to the
    /// customer, it was applied against the replacement sale's price instead.
    /// </summary>
    public decimal ExchangeCreditAppliedAmount { get; set; }
    /// <summary>C4 P1-E: sum of UPI refunds recorded but not yet confirmed or failed. Money that may or may not have left - not yet proven either way.</summary>
    public decimal PendingConfirmationAmount { get; set; }
    /// <summary>Reserved and not yet settled (Pending + Unknown), PLUS PendingConfirmationAmount: anything not yet proven to have left the shop.</summary>
    public decimal OutstandingRefundAmount { get; set; }
    public List<ReturnLedgerEntry> LedgerEntries { get; set; } = new();
}

// â”€â”€ Handler â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

public class GetReturnById_Handler : IRequestHandler<GetReturnById_Query, Result<GetReturnById_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly IRefundReservationAttemptTracker _attemptTracker;
    private readonly ICurrentUserContext? _user;

    // W2 slice 2a: the user is optional only so existing unit tests can build the handler without it.
    public GetReturnById_Handler(
        IAppDbContext context, ITenantContext tenantContext, IRefundReservationAttemptTracker attemptTracker,
        ICurrentUserContext? user = null)
    {
        _context = context;
        _tenantContext = tenantContext;
        _attemptTracker = attemptTracker;
        _user = user;
    }

    public async Task<Result<GetReturnById_Response>> Handle(
        GetReturnById_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        // C4 P0-C correction (27 Nov 2026): this is a reservation-touching
        // handler (it reads and displays RefundReservation.State), so per
        // RefundReservationSweeper's own documented contract it must sweep
        // stale settlement attempts before reading - otherwise a reservation
        // whose attempt went stale is never promoted to Unknown until some
        // OTHER handler happens to run for this tenant, and the manager
        // resolution UI (gated on State == Unknown) never appears just from
        // reloading this page. The sweep is on its own independent
        // connection, tenant-scoped, and a no-op when nothing is stale - it
        // never touches a Pending reservation whose SettlementAttemptedAt is
        // null, however old ReservedAt is, and never crosses tenants.
        await BoutiquePOS.Application.Features.Returns.Common.RefundReservationSweeper.SweepAsync(
            _attemptTracker, tenantId, cancellationToken);

        var ret = await _context.SaleReturns
            .Include(r => r.Items)
                .ThenInclude(i => i.OriginalSaleItem)
                    .ThenInclude(si => si.ProductVariant)
                        .ThenInclude(v => v.Product)
            .Include(r => r.OriginalSale)
                .ThenInclude(s => s.Invoice)
            .Include(r => r.ExchangeTransaction)
                .ThenInclude(e => e!.ReplacementProductVariant)
                    .ThenInclude(v => v.Product)
            .Include(r => r.ExchangeTransaction)
                .ThenInclude(e => e!.ReplacementSale)
                    .ThenInclude(s => s!.Invoice)
            .Include(r => r.RefundTransactions)
            .FirstOrDefaultAsync(r => r.Id == request.ReturnId && r.TenantId == tenantId, cancellationToken);

        if (ret is null)
            return Result<GetReturnById_Response>.Failure("Return not found.");

        // W2 slice 2a: a return of a shop is visible only to users who can see that shop.
        if (_user is not null && !await BoutiquePOS.Application.Features.Organization.ShopScopeService.CanViewRecordAsync(
                _context, tenantId, _user.UserId, _user.Role, ret.ShopId, cancellationToken))
            return Result<GetReturnById_Response>.Failure("Return not found.");

        // Load return ledger entries separately (avoid cartesian explosion)
        var ledgerEntries = await _context.ReturnLedger
            .Where(l => l.SaleReturnId == ret.Id && l.TenantId == tenantId)
            .Join(_context.ProductVariants, l => l.ProductVariantId, v => v.Id,
                (l, v) => new ReturnLedgerEntry
                {
                    ReturnLedgerId    = l.Id,
                    ProductVariantId  = l.ProductVariantId,
                    Sku               = v.Sku,
                    Quantity          = l.ReturnQuantity,
                    UnitPrice         = l.UnitPrice,
                    LineRefundAmount  = l.LineRefundAmount,
                    MovementType      = l.MovementType,
                    InventoryLedgerId = l.InventoryLedgerId,
                    OccurredAt        = l.OccurredAt
                })
            .ToListAsync(cancellationToken);

        ExchangeDetail? exchangeDetail = null;
        if (ret.ExchangeTransaction is { } ex)
        {
            exchangeDetail = new ExchangeDetail
            {
                ExchangeTransactionId       = ex.Id,
                ReplacementProductVariantId = ex.ReplacementProductVariantId,
                ReplacementSku              = ex.ReplacementProductVariant.Sku,
                ReplacementProductName      = ex.ReplacementProductVariant.Product.Name,
                ReplacementQuantity         = ex.ReplacementQuantity,
                ReplacementUnitPrice        = ex.ReplacementUnitPrice,
                DifferenceAmount            = ex.DifferenceAmount,
                // C4 ADR 007 Step 4: legacy (pre-rewrite) rows have no linked
                // replacement sale - label them so they are never mistaken for
                // a fully-accounted modern exchange.
                IsLegacyExchange            = ex.ReplacementSaleId is null,
                ReplacementSaleId           = ex.ReplacementSaleId,
                ReplacementInvoiceNumber    = ex.ReplacementSale?.Invoice?.InvoiceNumber,
                ExchangeCreditApplied       = ex.ExchangeCreditApplied
            };
        }

        var refunds = ret.RefundTransactions
            .OrderBy(rf => rf.RefundedAt)
            .Select(rf => new RefundDetail
            {
                RefundTransactionId = rf.Id,
                RefundMode          = rf.RefundMode,
                RefundAmount        = rf.RefundAmount,
                ReferenceNumber     = rf.ReferenceNumber,
                RefundedAt          = rf.RefundedAt,
                RefundReservationId = rf.RefundReservationId,
                ConfirmationStatus  = rf.ConfirmationStatus,
                ConfirmedAt         = rf.ConfirmedAt,
                ConfirmedByUserId   = rf.ConfirmedByUserId,
                ConfirmationNote    = rf.ConfirmationNote
            })
            .ToList();
        var refundDetail = refunds.LastOrDefault();

        var itemIds = ret.Items.Select(i => i.Id).ToList();
        var reservations = await _context.RefundReservations
            .AsNoTracking()
            .Where(rr => rr.TenantId == tenantId && itemIds.Contains(rr.SaleReturnItemId))
            .OrderBy(rr => rr.ReservedAt)
            .Select(rr => new ReservationDetail
            {
                RefundReservationId = rr.Id,
                SaleReturnItemId    = rr.SaleReturnItemId,
                ReservedQuantity    = rr.ReservedQuantity,
                ReservedAmount      = rr.ReservedAmount,
                State               = rr.State,
                ReservedAt          = rr.ReservedAt,
                ResolvedAt          = rr.ResolvedAt,
                ResolutionReason    = rr.ResolutionReason,
                ResolvedByUserId     = rr.ResolvedByUserId
            })
            .ToListAsync(cancellationToken);

        // W5.1-4 (F-47 display): what this return took off the dues still owed on the bill.
        var duesLowered = -(await _context.CustomerLedgers.AsNoTracking()
            .Where(l => l.TenantId == tenantId && l.ReferenceType == BoutiquePOS.Application.Features.Returns.Common.CreditReturnRule.LedgerReferenceType
                        && l.ReferenceId == ret.Id)
            .SumAsync(l => (decimal?)l.AmountDelta, cancellationToken) ?? 0m);

        return Result<GetReturnById_Response>.Success(new GetReturnById_Response
        {
            DuesLowered           = duesLowered,
            MoneyRefundable       = Math.Max(0m, ret.TotalRefundableAmount - duesLowered),
            SaleReturnId          = ret.Id,
            OriginalSaleId        = ret.OriginalSaleId,
            InvoiceNumber         = ret.OriginalSale.Invoice?.InvoiceNumber ?? string.Empty,
            ReturnDate            = ret.ReturnDate,
            Status                = ret.Status,
            ReturnReason          = ret.ReturnReason,
            Notes                 = ret.Notes,
            TotalRefundableAmount = ret.TotalRefundableAmount,
            IsExchange            = ret.ExchangeTransaction is not null,
            Items = ret.Items.Select(i => new ReturnItemDetail
            {
                SaleReturnItemId = i.Id,
                ProductVariantId = i.ProductVariantId,
                ProductName      = i.OriginalSaleItem.ProductVariant.Product.Name,
                Sku              = i.OriginalSaleItem.ProductVariant.Sku,
                Size             = i.OriginalSaleItem.ProductVariant.Size,
                Color            = i.OriginalSaleItem.ProductVariant.Color,
                ReturnQuantity   = i.ReturnQuantity,
                UnitPrice        = i.UnitPrice,
                LineTotal        = i.LineTotal,
                TaxableAmount    = i.TaxableAmountSnapshot,
                GstAmount        = i.GstAmountSnapshot
            }).ToList(),
            Exchange       = exchangeDetail,
            Refund         = refundDetail,
            Refunds        = refunds,
            Reservations   = reservations,
            RefundedAmount = refunds
                .Where(rf => rf.ConfirmationStatus == RefundConfirmationStatus.Confirmed
                          && rf.RefundMode != PaymentMode.ExchangeCredit)
                .Sum(rf => rf.RefundAmount),
            ExchangeCreditAppliedAmount = refunds
                .Where(rf => rf.ConfirmationStatus == RefundConfirmationStatus.Confirmed
                          && rf.RefundMode == PaymentMode.ExchangeCredit)
                .Sum(rf => rf.RefundAmount),
            PendingConfirmationAmount = refunds
                .Where(rf => rf.ConfirmationStatus == RefundConfirmationStatus.PendingConfirmation)
                .Sum(rf => rf.RefundAmount),
            OutstandingRefundAmount = reservations
                .Where(rr => rr.State == RefundReservationState.Pending
                          || rr.State == RefundReservationState.Unknown)
                .Sum(rr => rr.ReservedAmount)
            + refunds
                .Where(rf => rf.ConfirmationStatus == RefundConfirmationStatus.PendingConfirmation)
                .Sum(rf => rf.RefundAmount),
            LedgerEntries  = ledgerEntries
        });
    }
}

