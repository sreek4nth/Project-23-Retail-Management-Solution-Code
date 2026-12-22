using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Infrastructure.Persistence;

namespace BoutiquePOS.Tests;

// W4 slice 3: a posted supplier bill (bill row + its "bill posted" supplier ledger row) for tests that pay a
// supplier. Since G-19 a supplier can only be paid what is owed, so a payment test needs a bill first.
// SYNTHETIC bill numbers and amounts only.
internal static class W4_TestPayables
{
    public static async Task<Guid> PostedBillAsync(BoutiqueDbContext db, Guid tenantId, Guid supplierId, decimal amount,
        Guid userId, Guid? shopId = null, string? billNumber = null, int daysAgo = 0)
    {
        var now = DateTime.UtcNow.AddDays(-daysAgo);
        var bill = new SupplierBill
        {
            TenantId = tenantId, SupplierId = supplierId, BillNumber = billNumber ?? "SYN-" + Guid.NewGuid().ToString("N")[..8],
            BillDate = DateOnly.FromDateTime(now), ReceivedDate = now, State = SupplierBillState.Posted,
            SubTotal = amount, GrandTotal = amount, PostedAt = now, PostedByUserId = userId, CreatedAt = now,
        };
        db.SupplierBills.Add(bill);
        db.SupplierLedgers.Add(new SupplierLedger
        {
            TenantId = tenantId, SupplierId = supplierId, MovementType = SupplierLedgerMovementType.BillPosted, ReferenceId = bill.Id,
            AmountDelta = amount, BalanceAfter = 0m, Reason = $"Synthetic bill {bill.BillNumber}", ShopId = shopId,
            CreatedByUserId = userId, OccurredAt = now, CreatedAt = now,
        });
        await db.SaveChangesAsync();
        return bill.Id;
    }
}
