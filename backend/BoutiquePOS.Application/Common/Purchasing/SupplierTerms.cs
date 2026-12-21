using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Common.Purchasing;

// W3 slice 4 (NR-17): copies the supplier's purchase terms onto a bill when it posts, so the due date
// and the cash-discount window of that bill never change when the supplier's terms change later.
public static class SupplierTerms
{
    public static async Task FreezeAsync(IAppDbContext db, SupplierBill bill, CancellationToken ct)
    {
        var terms = await db.Suppliers.AsNoTracking().IgnoreQueryFilters()
            .Where(s => s.TenantId == bill.TenantId && s.Id == bill.SupplierId)
            .Select(s => new { s.CreditDays, s.CashDiscountPercent, s.CashDiscountDays })
            .FirstOrDefaultAsync(ct);
        if (terms is null) return;
        bill.DueDate = terms.CreditDays is int days ? bill.BillDate.AddDays(days) : null;
        bill.TermsCashDiscountPercent = terms.CashDiscountPercent;
        bill.CashDiscountUntil = terms.CashDiscountPercent is > 0m && terms.CashDiscountDays is int cdDays
            ? bill.BillDate.AddDays(cdDays)
            : null;
    }
}
