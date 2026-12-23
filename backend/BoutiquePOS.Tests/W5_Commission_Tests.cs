using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.Commission;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Commission;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W5 slice 1 (NR-19, ADM-13; check W5-01). Painter commission is a mechanism only (DEC-08 not approved):
//   - with no rule nothing is earned; a rule starts when the owner saves it (a bill made before it earns nothing);
//   - a linked, posted bill earns at the rule in force at its time, once; a posted partial return takes back its
//     share at the same rule, once; a pending return takes nothing; a void takes back what is left;
//   - a payout is never above the balance; the same operation ID pays once; a different request with that ID is
//     refused; a bill is linked once, by its cashier (same day) or an owner/manager;
//   - only the owner sets the rule; a cashier cannot pay.
// The rule used here (2% of taxable value) is SYNTHETIC and NOT an approved customer policy.
public class W5_Commission_Tests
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

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    [PostgreSqlC1Fact]
    public async Task Commission_is_earned_from_the_posted_bill_adjusted_by_returns_and_voids_and_paid_once()
    {
        var options = Options();
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w5-1-comm-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), nameof(UserRole.BoutiqueOwner));
        var manager = new As(Guid.NewGuid(), nameof(UserRole.StoreManager));
        var cashier = new As(Guid.NewGuid(), nameof(UserRole.Cashier));
        var otherCashier = new As(Guid.NewGuid(), nameof(UserRole.Cashier));
        Guid shopId, variantId;
        await using (var seed = new BoutiqueDbContext(options, tenant))
        {
            foreach (var (u, name, role) in new[] { (owner, "Demo Owner", UserRole.BoutiqueOwner), (manager, "Demo Manager", UserRole.StoreManager), (cashier, "Demo Cashier", UserRole.Cashier), (otherCashier, "Other Cashier", UserRole.Cashier) })
                seed.Users.Add(new User { Id = u.UserId, TenantId = tid, Email = $"{u.UserId:N}@demo.test", PasswordHash = "x", FullName = name, Role = role, IsActive = true });
            var entity = new LegalEntity { TenantId = tid, Name = "Synthetic Paints A Pvt Ltd" };
            var shop = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "P1", Name = "Synthetic painter shop" };
            seed.LegalEntities.Add(entity);
            seed.Shops.Add(shop);
            seed.UserShopGrants.Add(new UserShopGrant { TenantId = tid, UserId = manager.UserId, ShopId = shop.Id, Capability = ShopCapability.ManageStock, GrantedByUserId = owner.UserId });
            var category = new Category { TenantId = tid, Name = "Synthetic paints " + tid.ToString("N")[..6] };
            var product = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic emulsion", GstRate = 18m, IsActive = true, ProductCode = "SYN-C-" + tid.ToString("N")[..6] };
            var variant = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "SYN-C-" + tid.ToString("N")[..6], SellingPrice = 250m, IsActive = true };
            seed.Categories.Add(category);
            seed.Products.Add(product);
            seed.ProductVariants.Add(variant);
            await seed.SaveChangesAsync();
            (shopId, variantId) = (shop.Id, variant.Id);
        }
        await using var db = new BoutiqueDbContext(options, tenant);

        async Task<(Guid SaleId, Guid ItemId)> Bill(string number, DateTime at, As who)
        {
            db.ChangeTracker.Clear();
            var sale = new Sale { TenantId = tid, CashierUserId = who.UserId, ShopId = shopId, SubTotal = 1180m, TaxableTotal = 1000m, GstTotal = 180m, GrandTotal = 1180m, CreatedAt = at };
            var item = new SaleItem { TenantId = tid, SaleId = sale.Id, ProductVariantId = variantId, Quantity = 4m, UnitPrice = 295m, LineTotal = 1180m, TaxableAmount = 1000m, ProductNameSnapshot = "Synthetic emulsion", SkuSnapshot = "SYN" };
            db.Sales.Add(sale);
            db.SaleItems.Add(item);
            db.Invoices.Add(new Invoice { TenantId = tid, SaleId = sale.Id, InvoiceNumber = number + "-" + tid.ToString("N")[..6], InvoiceDate = DateOnly.FromDateTime(at), GrandTotal = 1180m });
            await db.SaveChangesAsync();
            return (sale.Id, item.Id);
        }
        async Task Return(Guid saleId, Guid itemId, decimal taxable, ReturnStatus status)
        {
            db.ChangeTracker.Clear();
            var r = new SaleReturn { TenantId = tid, OriginalSaleId = saleId, ReturnReason = "Synthetic return", Status = status, TotalRefundableAmount = taxable * 1.18m, ProcessedByUserId = owner.UserId, ShopId = shopId, ReturnDate = DateTime.UtcNow };
            db.SaleReturns.Add(r);
            db.SaleReturnItems.Add(new SaleReturnItem { TenantId = tid, SaleReturnId = r.Id, OriginalSaleItemId = itemId, ProductVariantId = variantId, ReturnQuantity = 1m, UnitPrice = 295m, LineTotal = taxable * 1.18m, TaxableAmountSnapshot = taxable, GstAmountSnapshot = taxable * 0.18m });
            await db.SaveChangesAsync();
        }
        Task<BoutiquePOS.Application.Common.Result<PainterItem>> Link(As who, Guid saleId, Guid painterId, string? key = null)
        {
            db.ChangeTracker.Clear();
            return new LinkPainter_Handler(db, tenant, who, new NoAudit()).Handle(new LinkPainter_Command { SaleId = saleId, PainterId = painterId, OperationKey = key }, default);
        }
        async Task<PainterStatement> Statement(Guid painterId)
        {
            db.ChangeTracker.Clear();
            var r = await new GetPainterStatement_Handler(db, tenant, manager).Handle(new GetPainterStatement_Query { PainterId = painterId }, default);
            Assert.True(r.IsSuccess, r.Error);
            return r.Data!;
        }
        Task<BoutiquePOS.Application.Common.Result<PainterStatement>> Pay(As who, Guid painterId, decimal amount, string key)
        {
            db.ChangeTracker.Clear();
            return new PayCommission_Handler(db, tenant, who, new NoAudit()).Handle(new PayCommission_Command
            {
                PainterId = painterId, Amount = amount, PaymentMode = PaymentMode.UPI, Reference = "UPI-SYN-PAY", ShopId = shopId, OperationKey = key,
            }, default);
        }

        // Painters: a cashier cannot add one; a manager can.
        db.ChangeTracker.Clear();
        Assert.Equal(CommissionErrors.Forbidden, (await new SavePainter_Handler(db, tenant, cashier, new NoAudit()).Handle(new SavePainter_Command { Name = "Synthetic Painter Ravi" }, default)).Code);
        db.ChangeTracker.Clear();
        var added = await new SavePainter_Handler(db, tenant, manager, new NoAudit()).Handle(new SavePainter_Command { Name = "Synthetic Painter Ravi", Mobile = "9000000099" }, default);
        Assert.True(added.IsSuccess, added.Error);
        var painterId = added.Data!.PainterId;

        // No rule yet: a linked bill earns nothing.
        var (early, _) = await Bill("SYN-EARLY", DateTime.UtcNow.AddHours(-1), cashier);
        Assert.True((await Link(owner, early, painterId)).IsSuccess);
        var s0 = await Statement(painterId);
        Assert.Equal((0m, 1, 0), (s0.Painter.Balance, s0.UnearnedBills, s0.Entries.Count));

        // Only the owner sets the rule; it starts now (the earlier bill still earns nothing).
        db.ChangeTracker.Clear();
        Assert.Equal(CommissionErrors.Forbidden, (await new SetCommissionRule_Handler(db, tenant, manager, new NoAudit()).Handle(new SetCommissionRule_Command { Basis = CommissionBasis.TaxableValue, RatePercent = 2m }, default)).Code);
        db.ChangeTracker.Clear();
        Assert.Equal(CommissionErrors.Invalid, (await new SetCommissionRule_Handler(db, tenant, owner, new NoAudit()).Handle(new SetCommissionRule_Command { Basis = CommissionBasis.TaxableValue, RatePercent = 60m }, default)).Code);
        db.ChangeTracker.Clear();
        var rule = await new SetCommissionRule_Handler(db, tenant, owner, new NoAudit()).Handle(new SetCommissionRule_Command { Basis = CommissionBasis.TaxableValue, RatePercent = 2m, Note = "SYNTHETIC - not approved (DEC-08)" }, default);
        Assert.True(rule.IsSuccess, rule.Error);
        Assert.Equal(1, rule.Data!.Version);

        // A bill after the rule: its cashier links it (same day), once; another cashier cannot.
        var (bill, item) = await Bill("SYN-B", DateTime.UtcNow.AddSeconds(1), cashier);
        Assert.Equal(CommissionErrors.Forbidden, (await Link(otherCashier, bill, painterId)).Code);
        Assert.True((await Link(cashier, bill, painterId, "w5-1-link-" + bill.ToString("N")[..8])).IsSuccess);
        Assert.Equal(CommissionErrors.AlreadyLinked, (await Link(owner, bill, painterId)).Code);
        var s1 = await Statement(painterId);
        Assert.Equal(20m, s1.Painter.Balance);                     // 2% of taxable 1000
        var earned = Assert.Single(s1.Entries, e => e.Kind == "Earned");
        Assert.Equal((1000m, 20m, 1), (earned.BaseAmount, earned.Amount, earned.RuleVersion!.Value));
        Assert.StartsWith("SYN-B-", earned.Document);

        // A pending return takes nothing; a posted partial return (taxable 250) takes back 5, once.
        await Return(bill, item, 100m, ReturnStatus.Pending);
        await Return(bill, item, 250m, ReturnStatus.Completed);
        var s2 = await Statement(painterId);
        Assert.Equal(15m, s2.Painter.Balance);
        Assert.Equal(-5m, Assert.Single(s2.Entries, e => e.Kind == "ReturnAdjustment").Amount);
        await Statement(painterId);
        db.ChangeTracker.Clear();
        Assert.Equal(2, await db.CommissionEntries.CountAsync(e => e.TenantId == tid));   // nothing counted twice

        // Payout: a cashier cannot pay; never above the balance; the same key pays once.
        Assert.Equal(CommissionErrors.Forbidden, (await Pay(cashier, painterId, 5m, "w5-1-pay-c-" + tid.ToString("N")[..8])).Code);
        Assert.Equal(CommissionErrors.MoreThanBalance, (await Pay(manager, painterId, 20m, "w5-1-pay-x-" + tid.ToString("N")[..8])).Code);
        var key = "w5-1-pay-" + tid.ToString("N")[..8];
        var paid = await Pay(manager, painterId, 10m, key);
        Assert.True(paid.IsSuccess, paid.Error);
        Assert.Equal((5m, -10m), (paid.Data!.Painter.Balance, paid.Data.Painter.Paid));
        var again = await Pay(manager, painterId, 10m, key);              // lost answer: retried with the same ID
        Assert.True(again.IsSuccess, again.Error);
        Assert.Equal(5m, again.Data!.Painter.Balance);
        Assert.Equal(OperationClaim.KeyConflict, (await Pay(manager, painterId, 3m, key)).Code);
        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.CommissionPayouts.CountAsync(p => p.TenantId == tid));

        // The bill is voided: what is still earned on it (15) is taken back once; the painter now owes 10.
        db.ChangeTracker.Clear();
        var sale = await db.Sales.SingleAsync(x => x.Id == bill);
        sale.VoidedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        var s3 = await Statement(painterId);
        Assert.Equal(-15m, Assert.Single(s3.Entries, e => e.Kind == "VoidAdjustment").Amount);
        Assert.Equal(-10m, s3.Painter.Balance);
        Assert.Equal(CommissionErrors.MoreThanBalance, (await Pay(manager, painterId, 1m, "w5-1-pay-y-" + tid.ToString("N")[..8])).Code);

        // The owner stops commission: a later linked bill earns nothing.
        db.ChangeTracker.Clear();
        Assert.True((await new SetCommissionRule_Handler(db, tenant, owner, new NoAudit()).Handle(new SetCommissionRule_Command { Basis = CommissionBasis.Stopped }, default)).IsSuccess);
        var (late, _) = await Bill("SYN-LATE", DateTime.UtcNow.AddSeconds(1), cashier);
        Assert.True((await Link(cashier, late, painterId)).IsSuccess);
        var s4 = await Statement(painterId);
        Assert.Equal(-10m, s4.Painter.Balance);
        Assert.Equal(2, s4.UnearnedBills);                         // the early bill and the late bill
    }
}
