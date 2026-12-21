using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Billing.VoidSale;

/// <summary>
/// C4 P0-5 (DEC-06 #7): void a whole posted sale with manager authorisation, a
/// recorded reason and an auditable reversal. Nothing is edited away: the sale is
/// marked VoidedAt and a SaleVoid row records what was given back. In one
/// transaction:
///   - stock returns to the shelf at the cost it left (UnitCostSnapshot, weighted
///     average merge, same rule as ProcessReturn), InventoryLedger MovementType.SaleVoid;
///   - cash goes back out of the sale's own shift drawer (the sale's ShiftId; the
///     window rule guarantees that shift is still open) - the sale's cash is then
///     excluded from expected cash, so the drawer nets to zero;
///   - a credit portion is reversed on the customer ledger (refused if already collected);
///   - redeemed store credit is re-issued;
///   - UPI/card tenders are recorded as NonCashReturned for reversal outside the till.
/// </summary>
public class VoidSale_Command : IRequest<Result<VoidSale_Response>>
{
    public Guid   SaleId          { get; set; }
    public string Reason          { get; set; } = string.Empty;
    public Guid   ApprovalTokenId { get; set; }
}

public class VoidSale_Response
{
    public Guid     SaleVoidId          { get; set; }
    public Guid     SaleId              { get; set; }
    public DateTime VoidedAt            { get; set; }
    public decimal  GrandTotal          { get; set; }
    public decimal  CashReturned        { get; set; }
    public decimal  NonCashReturned     { get; set; }
    public decimal  CreditReversed      { get; set; }
    public decimal  StoreCreditReissued { get; set; }
}

public class VoidSale_Validator : AbstractValidator<VoidSale_Command>
{
    public VoidSale_Validator()
    {
        RuleFor(x => x.SaleId).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().WithMessage("A reason is required to void a sale.").MaximumLength(500);
        RuleFor(x => x.ApprovalTokenId).NotEmpty().WithMessage("Manager approval is required to void a sale.");
    }
}

public class VoidSale_Handler : IRequestHandler<VoidSale_Command, Result<VoidSale_Response>>
{
    private readonly IAppDbContext       _db;
    private readonly ITenantContext      _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IStoreCreditService _storeCredit;
    private readonly IAuditLogService    _audit;

    public VoidSale_Handler(
        IAppDbContext db, ITenantContext tenant, ICurrentUserContext user,
        IStoreCreditService storeCredit, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _storeCredit = storeCredit; _audit = audit;
    }

    public async Task<Result<VoidSale_Response>> Handle(VoidSale_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        var userId   = _user.UserId;
        var reason   = request.Reason?.Trim() ?? string.Empty;
        if (reason.Length == 0)
            return Result<VoidSale_Response>.Failure("A reason is required to void a sale.");
        if (reason.Length > 500)
            return Result<VoidSale_Response>.Failure("Reason must be 500 characters or fewer.");

        await using var tx = _db.Database.CurrentTransaction is null
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;

        // 1. Lock the sale row: concurrent voids, and a return racing a void, serialise here.
        var sale = await _db.Sales
            .FromSqlRaw("SELECT * FROM sales WHERE \"Id\" = {0} AND \"TenantId\" = {1} FOR UPDATE",
                request.SaleId, tenantId)
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(cancellationToken);
        if (sale is null)
            return Result<VoidSale_Response>.Failure("Sale not found.", SaleVoidRules.NotFound);

        // W2 slice 2a (GAP-W1-021): a sale of a shop can only be voided by someone with Refund
        // in that shop (owners are group-wide). Sales made before shops were used are unchanged.
        if (sale.ShopId.HasValue
            && !await BoutiquePOS.Application.Features.Organization.ShopScopeService.UserHasAsync(
                _db, tenantId, userId, _user.Role, sale.ShopId.Value,
                BoutiquePOS.Domain.Entities.Organization.ShopCapability.Refund, cancellationToken))
            return Result<VoidSale_Response>.Failure(
                "You do not have Refund access in the shop of this sale.", "shop_access_denied");

        // 2. The sale's shift is share-locked so it cannot close mid-void (CloseShift takes FOR UPDATE).
        if (sale.ShiftId.HasValue)
        {
            await _db.Shifts
                .FromSqlRaw("SELECT * FROM shifts WHERE \"Id\" = {0} AND \"TenantId\" = {1} FOR SHARE",
                    sale.ShiftId.Value, tenantId)
                .IgnoreQueryFilters()
                .ToListAsync(cancellationToken);
        }

        // Lock the sale's item rows too: ProcessReturn / ProcessExchange lock these
        // before reading prior returns, so a return and a void on the same sale
        // serialise, and whichever commits second sees the first.
        await _db.SaleItems
            .FromSqlRaw("SELECT * FROM sale_items WHERE \"SaleId\" = {0} AND \"TenantId\" = {1} FOR UPDATE",
                sale.Id, tenantId)
            .IgnoreQueryFilters()
            .ToListAsync(cancellationToken);

        var eligible = await SaleVoidRules.CheckAsync(_db, tenantId, sale, cancellationToken);
        if (!eligible.IsSuccess)
            return Result<VoidSale_Response>.Failure(eligible.Error!, eligible.Code!);

        // 3. Manager approval: always required (DEC-06 #7), bound to sale + total + reason.
        var token = await _db.ApprovalTokens
            .FirstOrDefaultAsync(t => t.Id == request.ApprovalTokenId && t.TenantId == tenantId, cancellationToken);
        if (token is null)
            return Result<VoidSale_Response>.Failure("Manager approval is required to void a sale.", SaleVoidRules.ApprovalRequired);
        if (token.Purpose != ApprovalPurpose.Void)
            return Result<VoidSale_Response>.Failure("Approval token has the wrong purpose.", SaleVoidRules.ApprovalInvalid);
        if (token.ConsumedAt is not null || token.SupersededAt is not null)
            return Result<VoidSale_Response>.Failure("Approval token has already been used.", SaleVoidRules.ApprovalInvalid);
        if (token.ExpiresAt <= DateTime.UtcNow)
            return Result<VoidSale_Response>.Failure("Approval token has expired. Ask the manager to approve again.", SaleVoidRules.ApprovalInvalid);
        if (token.CashierUserId != userId)
            return Result<VoidSale_Response>.Failure("Approval token was issued to a different user.", SaleVoidRules.ApprovalInvalid);
        var expectedHash = ApprovalPayloadHasher.ComputeSaleVoidHash(sale.Id, sale.GrandTotal, reason);
        if (!string.Equals(expectedHash, token.ApprovedPayloadHash, StringComparison.OrdinalIgnoreCase))
            return Result<VoidSale_Response>.Failure(
                "The approval does not match this sale or reason. Ask the manager to approve again.",
                SaleVoidRules.ApprovalInvalid);

        var now = DateTime.UtcNow;
        var consumed = await _db.ApprovalTokens
            .Where(t => t.Id == token.Id && t.ConsumedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.ConsumedAt, now)
                .SetProperty(t => t.ReferenceEntityType, "Sale")
                .SetProperty(t => t.ReferenceEntityId, (Guid?)sale.Id), cancellationToken);
        if (consumed != 1)
            return Result<VoidSale_Response>.Failure("Approval token has already been used.", SaleVoidRules.ApprovalInvalid);

        var saleVoid = new SaleVoid
        {
            TenantId        = tenantId,
            SaleId          = sale.Id,
            Reason          = reason,
            VoidedAt        = now,
            VoidedByUserId  = userId,
            ApprovalTokenId = token.Id,
            ShiftId         = sale.ShiftId,
            GrandTotal      = sale.GrandTotal,
            CreatedAt       = now,
        };

        // 4. Tenders.
        var splits = await (
            from ps in _db.PaymentSplits
            join p in _db.Payments on ps.PaymentId equals p.Id
            where p.SaleId == sale.Id && ps.TenantId == tenantId
            select new { ps.PaymentMode, ps.Amount }
        ).ToListAsync(cancellationToken);

        saleVoid.CashReturned    = splits.Where(s => s.PaymentMode == PaymentMode.Cash).Sum(s => s.Amount);
        saleVoid.NonCashReturned = splits.Where(s => s.PaymentMode == PaymentMode.UPI || s.PaymentMode == PaymentMode.Card).Sum(s => s.Amount);

        var storeCreditUsed = splits.Where(s => s.PaymentMode == PaymentMode.StoreCredit).Sum(s => s.Amount);
        if (storeCreditUsed > 0m)
        {
            if (!sale.CustomerId.HasValue)
                return Result<VoidSale_Response>.Failure("Store credit was used without a customer on this sale; it cannot be re-issued automatically.");
            await _storeCredit.IssueAsync(tenantId, sale.CustomerId.Value, storeCreditUsed,
                "SaleVoid", saleVoid.Id, userId, cancellationToken);
            saleVoid.StoreCreditReissued = storeCreditUsed;
        }

        // 5. Credit portion: reverse the sale's ledger debit (collections were checked in the rules).
        var creditRows = await _db.CustomerLedgers
            .Where(l => l.TenantId == tenantId && l.ReferenceType == "Sale" && l.ReferenceId == sale.Id
                     && l.State == CustomerLedgerState.Posted)
            .ToListAsync(cancellationToken);
        foreach (var debit in creditRows)
        {
            var balance = await _db.CustomerLedgers
                .Where(l => l.TenantId == tenantId && l.CustomerId == debit.CustomerId && l.State == CustomerLedgerState.Posted)
                .SumAsync(l => (decimal?)l.AmountDelta, cancellationToken) ?? 0m;
            _db.CustomerLedgers.Add(new CustomerLedger
            {
                TenantId        = tenantId,
                CustomerId      = debit.CustomerId,
                AmountDelta     = -debit.AmountDelta,
                BalanceAfter    = balance - debit.AmountDelta,
                State           = CustomerLedgerState.Posted,
                ReferenceType   = "SaleVoid",
                ReferenceId     = sale.Id,
                PostedAt        = now,
                CreatedByUserId = userId,
                Notes           = $"Void of sale: {reason}",
                CreatedAt       = now,
            });
            saleVoid.CreditReversed += debit.AmountDelta;
        }

        // 6. Stock back to the shelf at the cost it left.
        var items = await _db.SaleItems
            .Where(i => i.SaleId == sale.Id && i.TenantId == tenantId)
            .OrderBy(i => i.ProductVariantId)
            .ToListAsync(cancellationToken);
        var variantIds = items.Select(i => i.ProductVariantId).Distinct().ToList();
        var stocks = await _db.InventoryStocks
            .FromSqlRaw("SELECT * FROM inventory_stocks WHERE \"TenantId\" = {0} AND \"ProductVariantId\" = ANY({1}) FOR UPDATE",
                tenantId, variantIds)
            .IgnoreQueryFilters()
            .ToListAsync(cancellationToken);
        var stockByVariant = stocks.ToDictionary(s => s.ProductVariantId);

        foreach (var item in items)
        {
            var unitCost = item.UnitCostSnapshot;
            if (!stockByVariant.TryGetValue(item.ProductVariantId, out var stock))
            {
                stock = new InventoryStock
                {
                    TenantId = tenantId, ProductVariantId = item.ProductVariantId, QuantityOnHand = 0m,
                    AverageCost = unitCost, TotalCostValue = 0m, LastUpdatedAt = now,
                };
                _db.InventoryStocks.Add(stock);
                stockByVariant[item.ProductVariantId] = stock;
            }

            var before = stock.QuantityOnHand;
            var newQty = before + item.Quantity;
            if (unitCost.HasValue)
            {
                var value = before * (stock.AverageCost ?? 0m) + item.Quantity * unitCost.Value;
                stock.AverageCost    = newQty > 0m ? value / newQty : 0m;
                stock.TotalCostValue = value;
            }
            else if (stock.AverageCost.HasValue)
            {
                stock.TotalCostValue = stock.AverageCost.Value * newQty;
            }
            stock.QuantityOnHand = newQty;
            stock.LastUpdatedAt  = now;
            stock.UpdatedAt      = now;

            _db.InventoryLedger.Add(new InventoryLedger
            {
                TenantId         = tenantId,
                ProductVariantId = item.ProductVariantId,
                MovementType     = MovementType.SaleVoid,
                ReferenceId      = saleVoid.Id,
                QuantityBefore   = before,
                QuantityChange   = item.Quantity,
                QuantityAfter    = newQty,
                UnitCost         = unitCost,
                CostDelta        = unitCost.HasValue ? item.Quantity * unitCost.Value : null,
                Reason           = $"Sale void - {item.Quantity} units back to stock ({item.SkuSnapshot}): {reason}",
                CreatedByUserId  = userId,
                OccurredAt       = now,
            });
        }

        // 7. Mark the sale and record the void.
        sale.VoidedAt  = now;
        sale.UpdatedAt = now;
        _db.SaleVoids.Add(saleVoid);

        _audit.LogInTransaction(
            AuditAction.SaleVoided,
            "Sale",
            $"Sale voided: total {sale.GrandTotal:0.00}, cash back {saleVoid.CashReturned:0.00}, " +
            $"UPI/card back {saleVoid.NonCashReturned:0.00}, credit reversed {saleVoid.CreditReversed:0.00}, " +
            $"store credit re-issued {saleVoid.StoreCreditReissued:0.00}. Approval token {token.Id}. Reason: {reason}",
            sale.Id);

        await _db.SaveChangesAsync(cancellationToken);
        if (tx is not null) await tx.CommitAsync(cancellationToken);

        return Result<VoidSale_Response>.Success(new VoidSale_Response
        {
            SaleVoidId          = saleVoid.Id,
            SaleId              = sale.Id,
            VoidedAt            = now,
            GrandTotal          = sale.GrandTotal,
            CashReturned        = saleVoid.CashReturned,
            NonCashReturned     = saleVoid.NonCashReturned,
            CreditReversed      = saleVoid.CreditReversed,
            StoreCreditReissued = saleVoid.StoreCreditReissued,
        });
    }
}
