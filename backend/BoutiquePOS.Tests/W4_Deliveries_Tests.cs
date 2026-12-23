using BoutiquePOS.Application.Features.Billing.VoidSale;
using BoutiquePOS.Application.Features.Deliveries;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W4 slice 6 (NR-03, NR-09, NR-14, OPS-08; checks W4-01, W4-04). Cross-shop delivery of a Shop 1 bill from Shop 2:
//   - creating the task moves nothing; a failed attempt keeps it Pending (recoverable) and moves nothing;
//   - Delivered takes the goods from the supplying place once and gives them back to the billing shop's count;
//     the company stock is unchanged, no sale and no customer ledger row is added, and it cannot be delivered twice;
//   - the list shows the task to the billing and the supplying shop only; only supplying-shop staff mark it;
//   - more than is left on the bill is refused; a cancelled task frees its quantity; a bill with a delivery is
//     not voided;
//   - a delivery between two legal entities is refused until DEC-01.
// SYNTHETIC entities, shops, people, items and amounts only.
public class W4_Deliveries_Tests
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

    private sealed record Seeded(TenantContext Tenant, As Owner, As Shop1Cashier, As Shop2Staff, As Shop3Staff,
        Guid Shop1, Guid Shop2, Guid Shop3, Guid VariantId, Guid SaleId, Guid SaleItemId, string InvoiceNumber);

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    // Entity A has Shop 1 and Shop 2; entity B has Shop 3. A bill for 4 tins was made at Shop 1 (its place count
    // already went from 7 to 3); Shop 2 has 5 and Shop 3 has 2. Company stock 10 (= 3 + 5 + 2).
    private static async Task<Seeded> SeedAsync(DbContextOptions<BoutiqueDbContext> options, string label)
    {
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, label + "-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), "BoutiqueOwner");
        var c1 = new As(Guid.NewGuid(), "Cashier");
        var s2 = new As(Guid.NewGuid(), "Cashier");
        var s3 = new As(Guid.NewGuid(), "Cashier");
        await using var db = new BoutiqueDbContext(options, tenant);
        foreach (var (u, name, role) in new[] { (owner, "Demo Owner", UserRole.BoutiqueOwner), (c1, "Shop 1 Cashier", UserRole.Cashier), (s2, "Shop 2 Delivery", UserRole.Cashier), (s3, "Shop 3 Staff", UserRole.Cashier) })
            db.Users.Add(new User { Id = u.UserId, TenantId = tid, Email = $"{u.UserId:N}@demo.test", PasswordHash = "x", FullName = name, Role = role, IsActive = true });
        var a = new LegalEntity { TenantId = tid, Name = "Synthetic Paints A Pvt Ltd" };
        var b = new LegalEntity { TenantId = tid, Name = "Synthetic Paints B Traders" };
        var shop1 = new Shop { TenantId = tid, LegalEntityId = a.Id, Code = "C1", Name = "Synthetic billing shop" };
        var shop2 = new Shop { TenantId = tid, LegalEntityId = a.Id, Code = "C2", Name = "Synthetic delivery shop" };
        var shop3 = new Shop { TenantId = tid, LegalEntityId = b.Id, Code = "C3", Name = "Synthetic other-entity shop" };
        db.LegalEntities.AddRange(a, b);
        db.Shops.AddRange(shop1, shop2, shop3);
        db.UserShopGrants.AddRange(
            new UserShopGrant { TenantId = tid, UserId = c1.UserId, ShopId = shop1.Id, Capability = ShopCapability.Sell, GrantedByUserId = owner.UserId },
            new UserShopGrant { TenantId = tid, UserId = s2.UserId, ShopId = shop2.Id, Capability = ShopCapability.Sell, GrantedByUserId = owner.UserId },
            new UserShopGrant { TenantId = tid, UserId = s3.UserId, ShopId = shop3.Id, Capability = ShopCapability.Sell, GrantedByUserId = owner.UserId });

        var category = new Category { TenantId = tid, Name = "Synthetic paints " + tid.ToString("N")[..6] };
        var product = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic emulsion 20 L", GstRate = 18m, IsActive = true, ProductCode = "SYN-EM-" + tid.ToString("N")[..6] };
        var variant = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "SYN-EM20-" + tid.ToString("N")[..6], SellingPrice = 100m, IsActive = true };
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = variant.Id, QuantityOnHand = 10m });
        foreach (var (shop, qty) in new[] { (shop1.Id, 3m), (shop2.Id, 5m), (shop3.Id, 2m) })
            db.LocationStocks.Add(new LocationStock { TenantId = tid, ProductVariantId = variant.Id, LocationKind = StockLocationKind.Shop, LocationId = shop, ShopId = shop, QuantityOnHand = qty, LastUpdatedAt = DateTime.UtcNow });

        var sale = new Sale { TenantId = tid, CashierUserId = c1.UserId, ShopId = shop1.Id, SubTotal = 400m, TaxableTotal = 400m, GrandTotal = 400m };
        var item = new SaleItem { TenantId = tid, SaleId = sale.Id, ProductVariantId = variant.Id, Quantity = 4m, UnitPrice = 100m, LineTotal = 400m, TaxableAmount = 400m, ProductNameSnapshot = "Synthetic emulsion 20 L", SkuSnapshot = variant.Sku };
        var invoiceNumber = "SYN/C1/" + tid.ToString("N")[..6];
        db.Sales.Add(sale);
        db.SaleItems.Add(item);
        db.Invoices.Add(new Invoice { TenantId = tid, SaleId = sale.Id, InvoiceNumber = invoiceNumber, InvoiceDate = DateOnly.FromDateTime(DateTime.UtcNow), GrandTotal = 400m, CustomerNameSnapshot = "Synthetic customer", CustomerMobileSnapshot = "9000000001" });
        await db.SaveChangesAsync();
        return new Seeded(tenant, owner, c1, s2, s3, shop1.Id, shop2.Id, shop3.Id, variant.Id, sale.Id, item.Id, invoiceNumber);
    }

    private static Task<BoutiquePOS.Application.Common.Result<DeliveryTaskItem>> CreateAsync(BoutiqueDbContext db, Seeded s, As who, Guid fromShop, decimal qty)
    {
        db.ChangeTracker.Clear();
        return new CreateDeliveryTask_Handler(db, s.Tenant, who, new NoAudit()).Handle(new CreateDeliveryTask_Command
        {
            SaleId = s.SaleId, SupplyingKind = StockLocationKind.Shop, SupplyingLocationId = fromShop,
            Lines = new() { new DeliveryLineInput { SaleItemId = s.SaleItemId, Quantity = qty } },
            DeliveryAddress = "Synthetic site, plot 1",
        }, default);
    }

    private static Task<BoutiquePOS.Application.Common.Result<DeliveryTaskItem>> StepAsync(BoutiqueDbContext db, Seeded s, As who, Guid taskId, DeliveryStep step, string? text)
    {
        db.ChangeTracker.Clear();
        return new ChangeDelivery_Handler(db, s.Tenant, who, new NoAudit()).Handle(new ChangeDelivery_Command { DeliveryTaskId = taskId, Step = step, Text = text }, default);
    }

    private static async Task<Dictionary<Guid, decimal>> PlacesAsync(BoutiqueDbContext db, Seeded s)
    {
        db.ChangeTracker.Clear();
        return await db.LocationStocks.AsNoTracking().Where(l => l.ProductVariantId == s.VariantId).ToDictionaryAsync(l => l.LocationId, l => l.QuantityOnHand);
    }

    private static async Task<List<DeliveryTaskItem>> ListAsync(BoutiqueDbContext db, Seeded s, As who)
    {
        db.ChangeTracker.Clear();
        var r = await new ListDeliveries_Handler(db, s.Tenant, who, new ShopScopeService(db, s.Tenant, who)).Handle(new ListDeliveries_Query(), default);
        Assert.True(r.IsSuccess, r.Error);
        return r.Data!;
    }

    [PostgreSqlC1Fact]
    public async Task A_shop1_bill_delivered_from_shop2_moves_the_goods_once_and_makes_no_second_sale()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-6-deliver");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var salesBefore = await db.Sales.CountAsync();
        var ledgerBefore = await db.CustomerLedgers.CountAsync();

        var created = await CreateAsync(db, s, s.Shop1Cashier, s.Shop2, 4m);
        Assert.True(created.IsSuccess, created.Error);
        var task = created.Data!;
        Assert.Equal("Pending", task.State);
        Assert.Equal("Synthetic customer", task.CustomerName);                 // from the invoice
        Assert.Equal(new Dictionary<Guid, decimal> { [s.Shop1] = 3m, [s.Shop2] = 5m, [s.Shop3] = 2m }, await PlacesAsync(db, s));

        // Seen by the billing shop and the supplying shop, not by the other-entity shop.
        Assert.Single(await ListAsync(db, s, s.Shop1Cashier));
        var forShop2 = Assert.Single(await ListAsync(db, s, s.Shop2Staff));
        Assert.True(forShop2.CanDeliver);
        Assert.False(forShop2.CanCancel);
        Assert.Empty(await ListAsync(db, s, s.Shop3Staff));

        // Only the supplying shop marks it; a failed attempt keeps it pending and moves nothing.
        Assert.Equal(DeliveryErrors.Forbidden, (await StepAsync(db, s, s.Shop1Cashier, task.DeliveryTaskId, DeliveryStep.Delivered, null)).Code);
        Assert.Equal(DeliveryErrors.NotFound, (await StepAsync(db, s, s.Shop3Staff, task.DeliveryTaskId, DeliveryStep.Delivered, null)).Code);
        Assert.Equal(DeliveryErrors.Invalid, (await StepAsync(db, s, s.Shop2Staff, task.DeliveryTaskId, DeliveryStep.Failed, null)).Code);
        var failed = await StepAsync(db, s, s.Shop2Staff, task.DeliveryTaskId, DeliveryStep.Failed, "Customer not at site");
        Assert.True(failed.IsSuccess, failed.Error);
        Assert.Equal(("Pending", 1, "Customer not at site"), (failed.Data!.State, failed.Data.FailedAttempts, failed.Data.LastFailureReason));
        Assert.Equal(3m, (await PlacesAsync(db, s))[s.Shop1]);

        var delivered = await StepAsync(db, s, s.Shop2Staff, task.DeliveryTaskId, DeliveryStep.Delivered, "Site supervisor");
        Assert.True(delivered.IsSuccess, delivered.Error);
        Assert.Equal("Delivered", delivered.Data!.State);
        Assert.Equal(new[] { "Created", "AttemptFailed", "Delivered" }, delivered.Data.Events.Select(e => e.Kind).ToArray());
        // Shop 2 gave 4; Shop 1's count gets back the 4 its sale took; company stock unchanged; nothing else added.
        Assert.Equal(new Dictionary<Guid, decimal> { [s.Shop1] = 7m, [s.Shop2] = 1m, [s.Shop3] = 2m }, await PlacesAsync(db, s));
        Assert.Equal(10m, (await db.InventoryStocks.AsNoTracking().SingleAsync(x => x.ProductVariantId == s.VariantId)).QuantityOnHand);
        Assert.Equal(salesBefore, await db.Sales.CountAsync());
        Assert.Equal(ledgerBefore, await db.CustomerLedgers.CountAsync());
        var moves = await db.LocationStockMovements.AsNoTracking().Where(m => m.ReferenceId == task.DeliveryTaskId).ToListAsync();
        Assert.Equal(2, moves.Count);
        Assert.All(moves, m => Assert.Equal(ChangeDelivery_Handler.MovementSource, m.Source));

        // Once only.
        Assert.Equal(DeliveryErrors.NotPending, (await StepAsync(db, s, s.Shop2Staff, task.DeliveryTaskId, DeliveryStep.Delivered, null)).Code);
        Assert.Equal(1m, (await PlacesAsync(db, s))[s.Shop2]);
    }

    [PostgreSqlC1Fact]
    public async Task W5_0_a_delivery_from_a_place_without_enough_stock_is_refused_and_moves_nothing()
    {
        // W4 review 5.2 / GAP-W4-006: the server refuses the delivery; a warning is not an authorization for negative stock.
        var options = Options();
        var s = await SeedAsync(options, "w5-0-short");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var created = await CreateAsync(db, s, s.Shop1Cashier, s.Shop2, 4m);
        Assert.True(created.IsSuccess, created.Error);
        var taskId = created.Data!.DeliveryTaskId;

        // Shop 2 now holds only 1 (the other 4 went elsewhere).
        db.ChangeTracker.Clear();
        var row = await db.LocationStocks.SingleAsync(l => l.ProductVariantId == s.VariantId && l.LocationId == s.Shop2);
        row.QuantityOnHand = 1m;
        await db.SaveChangesAsync();
        var movesBefore = await db.LocationStockMovements.CountAsync();

        var refused = await StepAsync(db, s, s.Shop2Staff, taskId, DeliveryStep.Delivered, "Site supervisor");
        Assert.False(refused.IsSuccess);
        Assert.Equal(DeliveryErrors.StockShort, refused.Code);
        Assert.Contains("only 1", refused.Error);
        Assert.Equal(new Dictionary<Guid, decimal> { [s.Shop1] = 3m, [s.Shop2] = 1m, [s.Shop3] = 2m }, await PlacesAsync(db, s));
        Assert.Equal(movesBefore, await db.LocationStockMovements.CountAsync());
        db.ChangeTracker.Clear();
        var still = await db.DeliveryTasks.AsNoTracking().SingleAsync(t => t.Id == taskId);
        Assert.Equal(DeliveryTaskState.Pending, still.State);   // still waiting; nothing was posted

        // The owner cannot push it through either: the rule is the same for every role.
        Assert.Equal(DeliveryErrors.StockShort, (await StepAsync(db, s, s.Owner, taskId, DeliveryStep.Delivered, null)).Code);

        // After stock arrives at Shop 2, the same delivery goes through once.
        db.ChangeTracker.Clear();
        row = await db.LocationStocks.SingleAsync(l => l.ProductVariantId == s.VariantId && l.LocationId == s.Shop2);
        row.QuantityOnHand = 4m;
        await db.SaveChangesAsync();
        var delivered = await StepAsync(db, s, s.Shop2Staff, taskId, DeliveryStep.Delivered, "Site supervisor");
        Assert.True(delivered.IsSuccess, delivered.Error);
        Assert.Equal(new Dictionary<Guid, decimal> { [s.Shop1] = 7m, [s.Shop2] = 0m, [s.Shop3] = 2m }, await PlacesAsync(db, s));
    }

    [PostgreSqlC1Fact]
    public async Task Quantity_is_limited_to_what_is_left_and_a_bill_with_a_delivery_is_not_voided()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-6-limits");
        await using var db = new BoutiqueDbContext(options, s.Tenant);

        Assert.Equal(DeliveryErrors.TooMuch, (await CreateAsync(db, s, s.Shop1Cashier, s.Shop2, 5m)).Code);
        Assert.Equal(DeliveryErrors.Invalid, (await CreateAsync(db, s, s.Shop1Cashier, s.Shop1, 1m)).Code);   // same shop
        Assert.Equal(DeliveryErrors.Forbidden, (await CreateAsync(db, s, s.Shop2Staff, s.Shop2, 1m)).Code);   // not the billing shop

        var first = await CreateAsync(db, s, s.Shop1Cashier, s.Shop2, 3m);
        Assert.True(first.IsSuccess, first.Error);
        Assert.Equal(DeliveryErrors.TooMuch, (await CreateAsync(db, s, s.Shop1Cashier, s.Shop2, 2m)).Code);   // only 1 left

        db.ChangeTracker.Clear();
        var bill = await new GetDeliverableBill_Handler(db, s.Tenant, s.Shop1Cashier).Handle(new GetDeliverableBill_Query { InvoiceNumber = s.InvoiceNumber }, default);
        Assert.True(bill.IsSuccess, bill.Error);
        Assert.Equal((4m, 3m, 1m), (bill.Data!.Lines[0].Sold, bill.Data.Lines[0].OnDeliveries, bill.Data.Lines[0].Remaining));

        // The bill cannot be voided while it has a delivery.
        db.ChangeTracker.Clear();
        var sale = await db.Sales.AsNoTracking().SingleAsync(x => x.Id == s.SaleId);
        Assert.Equal(SaleVoidRules.HasDelivery, (await SaleVoidRules.CheckAsync(db, s.Tenant.TenantId, sale, default)).Code);

        // Cancel: cashier refused, owner with a reason; the quantity is free again.
        Assert.Equal(DeliveryErrors.Forbidden, (await StepAsync(db, s, s.Shop1Cashier, first.Data!.DeliveryTaskId, DeliveryStep.Cancel, "Customer changed mind")).Code);
        var cancelled = await StepAsync(db, s, s.Owner, first.Data.DeliveryTaskId, DeliveryStep.Cancel, "Customer will collect at Shop 1");
        Assert.True(cancelled.IsSuccess, cancelled.Error);
        Assert.Equal("Cancelled", cancelled.Data!.State);
        Assert.Equal(DeliveryErrors.NotPending, (await StepAsync(db, s, s.Shop2Staff, first.Data.DeliveryTaskId, DeliveryStep.Delivered, null)).Code);
        Assert.True((await CreateAsync(db, s, s.Shop1Cashier, s.Shop2, 4m)).IsSuccess);
        Assert.Equal(new Dictionary<Guid, decimal> { [s.Shop1] = 3m, [s.Shop2] = 5m, [s.Shop3] = 2m }, await PlacesAsync(db, s));
    }

    [PostgreSqlC1Fact]
    public async Task A_delivery_between_two_legal_entities_waits_for_DEC_01()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-6-dec01");
        await using var db = new BoutiqueDbContext(options, s.Tenant);

        // Only shops of the same entity are offered.
        var places = await new GetDeliveryPlaces_Handler(db, s.Tenant, s.Shop1Cashier).Handle(new GetDeliveryPlaces_Query { SaleId = s.SaleId }, default);
        Assert.True(places.IsSuccess, places.Error);
        Assert.Equal(s.Shop2, Assert.Single(places.Data!).ShopId);

        var refused = await CreateAsync(db, s, s.Owner, s.Shop3, 2m);
        Assert.Equal(DeliveryErrors.CrossEntity, refused.Code);
        Assert.Contains("DEC-01", refused.Error);
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.DeliveryTasks.CountAsync(t => t.SaleId == s.SaleId));
        Assert.Equal(new Dictionary<Guid, decimal> { [s.Shop1] = 3m, [s.Shop2] = 5m, [s.Shop3] = 2m }, await PlacesAsync(db, s));
    }
}
