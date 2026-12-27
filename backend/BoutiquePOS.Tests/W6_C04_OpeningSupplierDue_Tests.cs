using BoutiquePOS.Application.Features.OpeningData;
using BoutiquePOS.Application.Features.Reports.Business;
using BoutiquePOS.Application.Features.Reports.SupplierPayables;
using BoutiquePOS.Application.Features.SupplierPayments;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W6-C04 (W6 review, W6-01 / NR-23): an opening supplier due (stored as a posted "OPENING-<shop>" bill without lines,
// so the normal payment allocation can pay it) is a balance brought forward:
//   - no goods: no stock, no inventory ledger, no place movement;
//   - no tax: tax total 0 (no input-tax amount is created);
//   - not a purchase: not in the business summary purchases, the purchase report or the purchase documents
//     (fixed in W6-C04; before, it was counted as a purchase on its as-of date);
//   - a supplier due: in the payables report, and paid / reconciled like a bill.
// The final accounting classification is the accountant's decision (DEC-10c). All data is SYNTHETIC.
public class W6_C04_OpeningSupplierDue_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private sealed class NoAudit : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description, Guid? entityId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description, Guid? entityId = null) { }
    }

    [PostgreSqlC1Fact]
    public async Task An_opening_supplier_due_is_payable_but_is_not_stock_tax_or_a_purchase()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        var options = new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w6-c04-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), nameof(UserRole.BoutiqueOwner));
        var sfx = tid.ToString("N")[..6].ToUpperInvariant();
        Guid entityId, shopId, supplierId;
        await using (var seed = new BoutiqueDbContext(options, tenant))
        {
            seed.Users.Add(new User { Id = owner.UserId, TenantId = tid, Email = $"{owner.UserId:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true });
            var entity = new LegalEntity { TenantId = tid, Name = "Synthetic Paints " + sfx };
            var shop = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "S1", Name = "Synthetic main shop" };
            var supplier = new Supplier { TenantId = tid, SupplierCode = "SUP-C04-" + sfx, Name = "Synthetic Distributor " + sfx, IsActive = true, CreatedByUserId = owner.UserId };
            seed.LegalEntities.Add(entity);
            seed.Shops.Add(shop);
            seed.Suppliers.Add(supplier);
            await seed.SaveChangesAsync();
            (entityId, shopId, supplierId) = (entity.Id, shop.Id, supplier.Id);
        }

        await using var db = new BoutiqueDbContext(options, tenant);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var asOf = today.AddDays(-3);
        var dues = new List<OpeningRowInput> { new() { RowNumber = 1, Name = "Synthetic Distributor " + sfx, ShopCode = "S1", Amount = 15000m, AsOfDate = asOf } };
        var preview = (await new OpeningPreview_Handler(db, tenant, owner).Handle(new OpeningPreview_Query { Kind = OpeningImportKinds.SupplierDues, Rows = dues }, default)).Data!;
        var import = await new OpeningImport_Handler(db, tenant, owner, new NoAudit()).Handle(new OpeningImport_Command
            { Kind = OpeningImportKinds.SupplierDues, BatchHash = preview.BatchHash, Rows = dues, OperationKey = "w6c04-due-" + sfx }, default);
        Assert.True(import.IsSuccess, import.Error);
        Assert.Equal(1, import.Data!.ImportedRows);

        db.ChangeTracker.Clear();
        var bill = await db.SupplierBills.AsNoTracking().Include(b => b.Lines).SingleAsync(b => b.TenantId == tid && b.SupplierId == supplierId);
        Assert.Equal("OPENING-S1", bill.BillNumber);
        Assert.Null(bill.PurchaseOrderId);
        Assert.Empty(bill.Lines);
        Assert.Equal(0m, bill.TaxTotal);                                   // no tax amount, so no input-tax claim
        Assert.Equal(15000m, bill.GrandTotal);
        Assert.Contains("not a purchase", bill.Remarks);                  // distinguishable on the bill itself

        // No goods.
        Assert.False(await db.InventoryLedger.AnyAsync(l => l.TenantId == tid));
        Assert.False(await db.InventoryStocks.AnyAsync(s => s.TenantId == tid));
        Assert.False(await db.LocationStockMovements.AnyAsync(m => m.TenantId == tid));
        Assert.False(await db.GoodsReceipts.AnyAsync(g => g.TenantId == tid));

        // Not a purchase.
        var summary = await new GetBusinessSummary_Handler(db, tenant, owner).Handle(new GetBusinessSummary_Query { Scope = ReportScopeKind.Group, From = asOf, To = today }, default);
        Assert.True(summary.IsSuccess, summary.Error);
        Assert.Equal(0, summary.Data!.Total.PurchaseBills);
        Assert.Equal(0m, summary.Data.Total.PurchaseTotal);
        Assert.Equal(0m, summary.Data.Total.PurchaseTax);
        var purchases = await new GetPurchaseReport_Handler(db, tenant, owner).Handle(new GetPurchaseReport_Query { Scope = ReportScopeKind.Group, From = asOf, To = today }, default);
        Assert.True(purchases.IsSuccess, purchases.Error);
        Assert.Empty(purchases.Data!.Rows);

        // A supplier due: payable in the entity's books, paid and reconciled like a bill.
        var payables = (await new GetSupplierPayablesReport_Handler(db, tenant).Handle(new GetSupplierPayablesReport_Query(entityId), default)).Data!;
        Assert.Equal(15000m, payables.TotalPayable);
        var paid = await new RecordSupplierPayment_Handler(db, tenant, owner).Handle(new RecordSupplierPayment_Command
        {
            SupplierId = supplierId, PaymentDate = today, Amount = 4000m, PaymentMode = PaymentMode.UPI, Reference = "NEFT-SYN-" + sfx, ShopId = shopId,
            Allocations = new List<SupplierAllocationInput> { new() { SupplierBillId = bill.Id, Amount = 4000m } },
        }, default);
        Assert.True(paid.IsSuccess, paid.Error);
        db.ChangeTracker.Clear();
        var open = await new GetSupplierOpenBills_Handler(db, tenant, owner).Handle(new GetSupplierOpenBills_Query { SupplierId = supplierId, ShopId = shopId }, default);
        Assert.Equal(11000m, open.Data!.Bills.Single(b => b.SupplierBillId == bill.Id).Open);
        Assert.Equal(11000m, (await new GetSupplierPayablesReport_Handler(db, tenant).Handle(new GetSupplierPayablesReport_Query(entityId), default)).Data!.TotalPayable);
        Assert.False(await db.InventoryLedger.AnyAsync(l => l.TenantId == tid));   // paying it moves no stock either
    }
}
