using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Common.Shifts;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Features.Billing.GetSaleById;
using BoutiquePOS.Application.Features.GstInvoice.Get;
using BoutiquePOS.Application.Features.Returns.GetReturnHistory;
using BoutiquePOS.Application.Features.Returns.ProcessReturn;
using BoutiquePOS.Application.Features.Shifts.OpenShift;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using BoutiquePOS.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W2 slice 2a (GAP-W1-021): shop and counter on transactions.
//   - Once a group has shops, a shift is opened at an active shop + one of its active counters,
//     and the cashier needs Sell there.
//   - Sales, returns and refunds need such a shift; shop and counter are stamped from it on the
//     server; Sell (sale) / Refund (return) are checked in that shop; a bill of one shop can only
//     be returned in that shop.
//   - Staff only read sales/returns of shops they can see; owners see all.
// Groups without shops keep the C4 behaviour (covered by the existing regression suite).
public class W2_ShopCounter_Tests
{
    private sealed class TestUser : ICurrentUserContext
    {
        public Guid UserId { get; init; }
        public string Role { get; init; } = "Cashier";
    }

    private sealed class NoAudit : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description, Guid? entityId = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description, Guid? entityId = null) { }
    }

    private static string Cs()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        Assert.True(string.Equals("boutiquepos_c1",
            new NpgsqlConnectionStringBuilder(cs).Database, StringComparison.OrdinalIgnoreCase),
            "Integration tests must use boutiquepos_c1.");
        return cs!;
    }

    private sealed class Fixture
    {
        public required TenantContext Tenant { get; init; }
        public required BoutiqueDbContext Db { get; init; }
        public Guid ShopA, CounterA, ShopB, CounterB;
        public User Owner = null!;
        public ProductVariant Brush = null!;

        public User AddUser(string role, params (Guid shop, ShopCapability cap)[] grants)
        {
            var user = new User
            {
                TenantId = Tenant.TenantId, Email = $"{role.ToLowerInvariant()}-{Guid.NewGuid():N}@demo.test",
                PasswordHash = "x", FullName = "Demo " + role, Role = Enum.Parse<UserRole>(role), IsActive = true,
            };
            Db.Users.Add(user);
            foreach (var (shop, cap) in grants)
                Db.UserShopGrants.Add(new UserShopGrant
                {
                    TenantId = Tenant.TenantId, UserId = user.Id, ShopId = shop, Capability = cap,
                    GrantedByUserId = Owner?.Id ?? user.Id,
                });
            return user;
        }

        public OpenShift_Handler OpenShift(User actor) =>
            new(Db, Tenant, new TestUser { UserId = actor.Id, Role = actor.Role.ToString() }, new NoAudit());

        public CompleteSale_Handler Sale(User actor)
        {
            var u = new TestUser { UserId = actor.Id, Role = actor.Role.ToString() };
            return new CompleteSale_Handler(Db, Tenant, u, new InvoiceNumberGenerator(Db, Tenant),
                new AuditLogService(Db, Tenant, u, new HttpContextAccessor()), new StoreCreditService(Db));
        }

        public ProcessReturn_Handler Return(User actor) =>
            new(Db, Tenant, new TestUser { UserId = actor.Id, Role = actor.Role.ToString() });

        public static CompleteSale_Command OneBrush(Guid variantId, PaymentMode mode = PaymentMode.UPI) => new()
        {
            Items = new List<CompleteSaleLineInput> { new() { ProductVariantId = variantId, Quantity = 1 } },
            Payments = new List<CompleteSalePaymentInput>
            {
                mode == PaymentMode.Cash
                    ? new CompleteSalePaymentInput { PaymentMode = PaymentMode.Cash, Amount = 250m, CashReceived = 250m }
                    : new CompleteSalePaymentInput { PaymentMode = mode, Amount = 250m, ReferenceNumber = "UPI-" + Guid.NewGuid().ToString("N")[..8], Operator = "Demo cashier" },
            },
        };
    }

    private static async Task<Fixture> NewFixtureAsync(BoutiqueDbContext db, TenantContext tenant)
    {
        var f = new Fixture { Tenant = tenant, Db = db };
        var tid = tenant.TenantId;

        f.Owner = f.AddUser("BoutiqueOwner");
        var entity = new LegalEntity { TenantId = tid, Name = "Demo Paints Pvt Ltd" };
        var shopA = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "S1", Name = "Main shop" };
        var shopB = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "S2", Name = "Town shop" };
        var counterA = new Counter { TenantId = tid, ShopId = shopA.Id, Code = "C1", Name = "Counter 1" };
        var counterB = new Counter { TenantId = tid, ShopId = shopB.Id, Code = "C1", Name = "Counter 1" };
        db.LegalEntities.Add(entity);
        db.Shops.AddRange(shopA, shopB);
        db.Counters.AddRange(counterA, counterB);
        (f.ShopA, f.ShopB, f.CounterA, f.CounterB) = (shopA.Id, shopB.Id, counterA.Id, counterB.Id);

        var category = new Category { TenantId = tid, Name = "Paints" };
        var product = new Product
        {
            TenantId = tid, Name = "Paint brush 4 inch", ProductCode = "PC-BRUSH4", HsnCode = "9603",
            CategoryId = category.Id, GstRate = 18m, IsTaxInclusive = true, IsActive = true,
        };
        f.Brush = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "BRUSH-4", SellingPrice = 250m, IsActive = true };
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(f.Brush);
        db.InventoryStocks.Add(new InventoryStock
        {
            TenantId = tid, ProductVariantId = f.Brush.Id, QuantityOnHand = 20, LastUpdatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        return f;
    }

    private static TenantContext NewTenant(string label)
    {
        var tid = Guid.NewGuid();
        var t = new TenantContext();
        t.SetTenant(tid, label + "-" + tid.ToString("N")[..8]);
        return t;
    }

    [PostgreSqlC1Fact]
    public async Task Shift_opens_only_at_an_active_counter_of_a_shop_where_the_cashier_can_sell()
    {
        var tenant = NewTenant("w2-shift");
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(Cs()).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var f = await NewFixtureAsync(db, tenant);
        var cashier = f.AddUser("Cashier", (f.ShopA, ShopCapability.Sell));
        await db.SaveChangesAsync();
        var open = f.OpenShift(cashier);

        var noShop = await open.Handle(new OpenShift_Command { OpeningFloat = 500m }, default);
        Assert.Equal("shop_counter_required", noShop.Code);

        var otherShopsCounter = await open.Handle(new OpenShift_Command { OpeningFloat = 500m, ShopId = f.ShopA, CounterId = f.CounterB }, default);
        Assert.Equal("invalid_counter", otherShopsCounter.Code);

        var noSellThere = await open.Handle(new OpenShift_Command { OpeningFloat = 500m, ShopId = f.ShopB, CounterId = f.CounterB }, default);
        Assert.Equal(ShiftGuard.ShopAccessDeniedCode, noSellThere.Code);

        var ok = await open.Handle(new OpenShift_Command { OpeningFloat = 500m, ShopId = f.ShopA, CounterId = f.CounterA }, default);
        Assert.True(ok.IsSuccess, ok.Error);
        var shift = await db.Shifts.AsNoTracking().SingleAsync(s => s.Id == ok.Data!.ShiftId);
        Assert.Equal(f.ShopA, shift.ShopId);
        Assert.Equal(f.CounterA, shift.CounterId);
    }

    [PostgreSqlC1Fact]
    public async Task Sale_takes_shop_and_counter_from_the_shift_and_needs_Sell_in_that_shop()
    {
        var tenant = NewTenant("w2-sale");
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(Cs()).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var f = await NewFixtureAsync(db, tenant);
        var cashier = f.AddUser("Cashier", (f.ShopA, ShopCapability.Sell));
        var legacy = f.AddUser("Cashier", (f.ShopA, ShopCapability.Sell));
        await db.SaveChangesAsync();

        // With shops, even a UPI sale needs a shift (C4 needed one for cash only).
        var noShift = await f.Sale(cashier).Handle(Fixture.OneBrush(f.Brush.Id), default);
        Assert.False(noShift.IsSuccess);
        Assert.Equal(ShiftGuard.NoOpenShiftCode, noShift.Code);
        Assert.Equal(ShiftGuard.NoOpenShopShiftMessage, noShift.Error);

        // A shift opened before shops were used (no shop) cannot post.
        await TestShifts.EnsureOpenAsync(db, tenant.TenantId, legacy.Id);
        var oldShift = await f.Sale(legacy).Handle(Fixture.OneBrush(f.Brush.Id), default);
        Assert.Equal(ShiftGuard.ShiftWithoutShopCode, oldShift.Code);

        var opened = await f.OpenShift(cashier).Handle(new OpenShift_Command { OpeningFloat = 0m, ShopId = f.ShopA, CounterId = f.CounterA }, default);
        Assert.True(opened.IsSuccess, opened.Error);

        var sale = await f.Sale(cashier).Handle(Fixture.OneBrush(f.Brush.Id, PaymentMode.Cash), default);
        Assert.True(sale.IsSuccess, sale.Error);
        var posted = await db.Sales.AsNoTracking().SingleAsync(s => s.Id == sale.Data!.SaleId);
        Assert.Equal(f.ShopA, posted.ShopId);
        Assert.Equal(f.CounterA, posted.CounterId);
        Assert.Equal(opened.Data!.ShiftId, posted.ShiftId);

        // Sell revoked after the shift opened: the next sale is refused on the server.
        var grant = await db.UserShopGrants.SingleAsync(g => g.UserId == cashier.Id);
        grant.RevokedAt = DateTime.UtcNow;
        grant.RevokedByUserId = f.Owner.Id;
        await db.SaveChangesAsync();
        var revoked = await f.Sale(cashier).Handle(Fixture.OneBrush(f.Brush.Id), default);
        Assert.Equal(ShiftGuard.ShopAccessDeniedCode, revoked.Code);
        Assert.Equal(1, await db.Sales.CountAsync(s => s.TenantId == tenant.TenantId));
    }

    [PostgreSqlC1Fact]
    public async Task Return_is_taken_only_in_the_bills_shop_with_Refund_and_records_that_shop()
    {
        var tenant = NewTenant("w2-return");
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(Cs()).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var f = await NewFixtureAsync(db, tenant);
        var mainCashier = f.AddUser("Cashier", (f.ShopA, ShopCapability.Sell), (f.ShopA, ShopCapability.Refund));
        var sellOnly = f.AddUser("Cashier", (f.ShopA, ShopCapability.Sell));
        var townCashier = f.AddUser("Cashier", (f.ShopB, ShopCapability.Sell), (f.ShopB, ShopCapability.Refund));
        await db.SaveChangesAsync();
        foreach (var (user, shop, counter) in new[] { (mainCashier, f.ShopA, f.CounterA), (sellOnly, f.ShopA, f.CounterA), (townCashier, f.ShopB, f.CounterB) })
        {
            var opened = await f.OpenShift(user).Handle(new OpenShift_Command { ShopId = shop, CounterId = counter }, default);
            Assert.True(opened.IsSuccess, opened.Error);
        }

        var sale = await f.Sale(mainCashier).Handle(Fixture.OneBrush(f.Brush.Id), default);
        Assert.True(sale.IsSuccess, sale.Error);
        var saleItemId = (await db.SaleItems.AsNoTracking().SingleAsync(i => i.SaleId == sale.Data!.SaleId)).Id;
        ProcessReturn_Command ReturnOne() => new()
        {
            OriginalSaleId = sale.Data!.SaleId, ReturnReason = "Wrong size",
            Items = new List<ReturnItemInput> { new() { SaleItemId = saleItemId, ReturnQuantity = 1 } },
        };

        var otherShop = await f.Return(townCashier).Handle(ReturnOne(), default);
        Assert.Equal(ShiftGuard.WrongShopCode, otherShop.Code);

        var noRefund = await f.Return(sellOnly).Handle(ReturnOne(), default);
        Assert.Equal(ShiftGuard.ShopAccessDeniedCode, noRefund.Code);
        Assert.Equal(0, await db.SaleReturns.CountAsync(r => r.TenantId == tenant.TenantId));

        var ok = await f.Return(mainCashier).Handle(ReturnOne(), default);
        Assert.True(ok.IsSuccess, ok.Error);
        var saved = await db.SaleReturns.AsNoTracking().SingleAsync(r => r.Id == ok.Data!.SaleReturnId);
        Assert.Equal(f.ShopA, saved.ShopId);
        Assert.Equal(f.CounterA, saved.CounterId);
    }

    [PostgreSqlC1Fact]
    public async Task Staff_read_only_bills_and_returns_of_their_shops_owner_reads_all()
    {
        var tenant = NewTenant("w2-read");
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(Cs()).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var f = await NewFixtureAsync(db, tenant);
        var mainCashier = f.AddUser("Cashier", (f.ShopA, ShopCapability.Sell), (f.ShopA, ShopCapability.Refund));
        var townCashier = f.AddUser("Cashier", (f.ShopB, ShopCapability.Sell));
        await db.SaveChangesAsync();
        var opened = await f.OpenShift(mainCashier).Handle(new OpenShift_Command { ShopId = f.ShopA, CounterId = f.CounterA }, default);
        Assert.True(opened.IsSuccess, opened.Error);
        var sale = await f.Sale(mainCashier).Handle(Fixture.OneBrush(f.Brush.Id), default);
        Assert.True(sale.IsSuccess, sale.Error);
        var saleItemId = (await db.SaleItems.AsNoTracking().SingleAsync(i => i.SaleId == sale.Data!.SaleId)).Id;
        var ret = await f.Return(mainCashier).Handle(new ProcessReturn_Command
        {
            OriginalSaleId = sale.Data!.SaleId, ReturnReason = "Damaged",
            Items = new List<ReturnItemInput> { new() { SaleItemId = saleItemId, ReturnQuantity = 1 } },
        }, default);
        Assert.True(ret.IsSuccess, ret.Error);

        TestUser As(User u) => new() { UserId = u.Id, Role = u.Role.ToString() };
        var query = new GetSaleById_Query { SaleId = sale.Data!.SaleId };
        var invoice = new GetGstInvoice_Query { SaleId = sale.Data!.SaleId };

        Assert.True((await new GetSaleById_Handler(db, tenant, As(mainCashier)).Handle(query, default)).IsSuccess);
        Assert.True((await new GetSaleById_Handler(db, tenant, As(f.Owner)).Handle(query, default)).IsSuccess);
        Assert.Equal("Sale not found.", (await new GetSaleById_Handler(db, tenant, As(townCashier)).Handle(query, default)).Error);
        Assert.True((await new GetGstInvoice_Handler(db, tenant, As(mainCashier)).Handle(invoice, default)).IsSuccess);
        Assert.Equal("Sale not found.", (await new GetGstInvoice_Handler(db, tenant, As(townCashier)).Handle(invoice, default)).Error);

        var historyTown = await new GetReturnHistory_Handler(db, tenant, As(townCashier)).Handle(new GetReturnHistory_Query(), default);
        Assert.Equal(0, historyTown.Data!.TotalCount);
        var historyMain = await new GetReturnHistory_Handler(db, tenant, As(mainCashier)).Handle(new GetReturnHistory_Query(), default);
        Assert.Equal(1, historyMain.Data!.TotalCount);
        var historyOwner = await new GetReturnHistory_Handler(db, tenant, As(f.Owner)).Handle(new GetReturnHistory_Query(), default);
        Assert.Equal(1, historyOwner.Data!.TotalCount);
    }
}
