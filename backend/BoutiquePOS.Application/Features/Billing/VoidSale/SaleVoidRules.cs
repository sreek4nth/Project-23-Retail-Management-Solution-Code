using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Billing.VoidSale;

/// <summary>
/// C4 P0-5 (DEC-06 #7): when a posted sale may be voided. Shared by the token
/// issuer (so a manager is not asked to approve something that cannot happen)
/// and by VoidSale (authoritative, re-checked under lock).
///
/// Owner decision 18 Nov 2026: void only while the sale's shift is open; a sale
/// with no shift (non-cash, no shift open) only on its own business day.
/// Whole-sale only: refused once any return/exchange exists, or once a collection
/// has been applied against the sale's credit portion.
/// </summary>
public static class SaleVoidRules
{
    public const string NotFound        = "sale_not_found";
    public const string AlreadyVoided   = "sale_already_voided";
    public const string HasReturns      = "sale_has_returns";
    public const string WindowClosed    = "void_window_closed";
    public const string CreditCollected = "credit_already_collected";
    public const string ApprovalRequired = "void_approval_required";
    public const string ApprovalInvalid  = "void_approval_invalid";
    public const string HasDelivery      = "sale_has_delivery";

    public static async Task<Result<bool>> CheckAsync(
        IAppDbContext db, Guid tenantId, Sale sale, CancellationToken ct)
    {
        if (sale.VoidedAt is not null
            || await db.SaleVoids.AnyAsync(v => v.TenantId == tenantId && v.SaleId == sale.Id, ct))
            return Result<bool>.Failure("This sale has already been voided.", AlreadyVoided);

        if (await db.SaleReturns.AnyAsync(r => r.TenantId == tenantId && r.OriginalSaleId == sale.Id, ct))
            return Result<bool>.Failure(
                "Items from this sale have been returned or exchanged, so it can no longer be voided. Use a return for the rest.",
                HasReturns);

        // W4 slice 6: a bill with a cross-shop delivery (pending or done) is not voided; cancel a pending delivery
        // first, and a delivered one is corrected by a return.
        if (await db.DeliveryTasks.AnyAsync(t => t.TenantId == tenantId && t.SaleId == sale.Id
                                                 && t.State != BoutiquePOS.Domain.Entities.Inventory.DeliveryTaskState.Cancelled, ct))
            return Result<bool>.Failure(
                "This bill has a delivery from another shop. Cancel a pending delivery first; a delivered one is corrected by a return.",
                HasDelivery);

        if (sale.ShiftId.HasValue)
        {
            var status = await db.Shifts
                .Where(s => s.Id == sale.ShiftId.Value && s.TenantId == tenantId)
                .Select(s => (ShiftStatus?)s.Status)
                .FirstOrDefaultAsync(ct);
            if (status != ShiftStatus.Open)
                return Result<bool>.Failure(
                    "The shift that took this sale is closed, so the sale can no longer be voided. Use a return instead.",
                    WindowClosed);
        }
        else
        {
            var config = await db.ShopConfigurations.FirstOrDefaultAsync(c => c.TenantId == tenantId, ct)
                         ?? new ShopConfiguration();
            if (BusinessDayResolver.GetBusinessDate(sale.CreatedAt, config)
                != BusinessDayResolver.GetBusinessDate(DateTime.UtcNow, config))
                return Result<bool>.Failure(
                    "This sale is from an earlier business day, so it can no longer be voided. Use a return instead.",
                    WindowClosed);
        }

        var creditLedgerIds = await db.CustomerLedgers
            .Where(l => l.TenantId == tenantId && l.ReferenceType == "Sale" && l.ReferenceId == sale.Id)
            .Select(l => l.Id)
            .ToListAsync(ct);
        if (creditLedgerIds.Count > 0
            && await db.CustomerCollectionAllocations.AnyAsync(
                   a => a.TenantId == tenantId && a.ReversedAt == null && creditLedgerIds.Contains(a.CustomerLedgerId), ct))
            return Result<bool>.Failure(
                "A payment has already been collected against this credit sale. Reverse the collection first, or use a return.",
                CreditCollected);

        return Result<bool>.Success(true);
    }
}
