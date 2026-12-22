using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Approvals.RequestCreditLimitToken;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Features.Deliveries;
using BoutiquePOS.Application.Features.ExceptionList;
using BoutiquePOS.Application.Features.Inventory.StockPlaces;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Application.Features.Returns.ProcessReturn;
using BoutiquePOS.Application.Features.Shifts.OpenShift;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Identity;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using BoutiquePOS.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W4 slice 7 (NR-10, NR-14, CTL-07, CTL-09, OPS-08; check W4-06):
//   - cross-shop return: goods still on a PENDING delivery cannot be returned; a return linked to a delivered
//     delivery is limited to what that delivery gave out, puts the goods back at the supplying place once
//     (company stock and places stay balanced) and makes one return with one refund; another entity's shop is
//     refused (DEC-01);
//   - over-limit credit: approved by a SECOND owner/manager with a PIN; the approval is bound to the person,
//     customer, credit amount, balance and limit; a token for another amount is refused by the sale;
//   - exception list: a failed delivery and a customer over the limit are listed; a cashier cannot see it.
// SYNTHETIC entities, shops, people, items, PINs and amounts only.
public class W4_ReturnsApprovals_Tests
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

    private sealed record Seeded(TenantContext Tenant, As Owner, As Manager, string ManagerEmail, As Cashier,
        Guid S1, Guid S2, Guid S3, Guid VariantId, Guid CustomerId, Guid SaleId, Guid SaleItemId, Guid Delivered, Guid Pending);

    private const string Pin = "4826";   // synthetic test PIN

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    // Entity A: S1 (billing, default place) and S2; entity B: S3. Company stock 10; 4 moved S1 -> S2.
    // A bill of 5 at S1 (S1 6 -> 1). Delivery 1 gives 3 from S2 and is delivered (S1 4, S2 1); delivery 2 (2 from S2)
    // is pending with one failed attempt. A customer has a limit of 1000 and owes 900.
    private static async Task<Seeded> SeedAsync(DbContextOptions<BoutiqueDbContext> options, string label)
    {
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, label + "-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), "BoutiqueOwner");
        var manager = new As(Guid.NewGuid(), "StoreManager");
        var cashier = new As(Guid.NewGuid(), "Cashier");
        var managerEmail = $"manager-{tid:N}@demo.test";
        await using var db = new BoutiqueDbContext(options, tenant);
        db.Users.AddRange(
            new User { Id = owner.UserId, TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true },
            new User { Id = manager.UserId, TenantId = tid, Email = managerEmail, PasswordHash = "x", PinHash = new PasswordHasher().Hash(Pin), FullName = "Demo Manager", Role = UserRole.StoreManager, IsActive = true },
            new User { Id = cashier.UserId, TenantId = tid, Email = $"cashier-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Cashier", Role = UserRole.Cashier, IsActive = true });
        var a = new LegalEntity { TenantId = tid, Name = "Synthetic Paints A Pvt Ltd" };
        var b = new LegalEntity { TenantId = tid, Name = "Synthetic Paints B Traders" };
        var s1 = new Shop { TenantId = tid, LegalEntityId = a.Id, Code = "S1", Name = "Synthetic billing shop" };
        var s2 = new Shop { TenantId = tid, LegalEntityId = a.Id, Code = "S2", Name = "Synthetic delivery shop" };
        var s3 = new Shop { TenantId = tid, LegalEntityId = b.Id, Code = "S3", Name = "Synthetic other-entity shop" };
        var k1 = new Counter { TenantId = tid, ShopId = s1.Id, Code = "K1", Name = "Counter 1" };
        db.LegalEntities.AddRange(a, b);
        db.Shops.AddRange(s1, s2, s3);
        db.Counters.Add(k1);
        db.UserShopGrants.Add(new UserShopGrant { TenantId = tid, UserId = manager.UserId, ShopId = s1.Id, Capability = ShopCapability.View, GrantedByUserId = owner.UserId });
        var category = new Category { TenantId = tid, Name = "Synthetic emulsions" };
        var product = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic emulsion 20 L", ProductCode = "SYN-EM", HsnCode = "3209", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var variant = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "SYN-EM20", CostPrice = 150m, SellingPrice = 250m, IsActive = true };
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = variant.Id, QuantityOnHand = 10m, LastUpdatedAt = DateTime.UtcNow });
        var customer = new Customer { TenantId = tid, Name = "Synthetic contractor", MobileNumber = "9" + Guid.NewGuid().ToString("N")[..9], IsActive = true };
        db.Customers.Add(customer);
        db.CreditLimitApprovals.Add(new CreditLimitApproval { TenantId = tid, CustomerId = customer.Id, RequestedAmount = 1000m, ApprovedAmount = 1000m, State = CreditLimitApprovalState.Approved, RequestedByUserId = owner.UserId, ApprovedByUserId = owner.UserId, ApprovedAt = DateTime.UtcNow });
        db.CustomerLedgers.Add(new CustomerLedger { TenantId = tid, CustomerId = customer.Id, State = CustomerLedgerState.Posted, ReferenceType = "OpeningBalance", ReferenceId = Guid.NewGuid(), AmountDelta = 900m, BalanceAfter = 900m, PostedAt = DateTime.UtcNow, ShopId = s1.Id });
        await db.SaveChangesAsync();

        var moved = await new PostStockTransfer_Handler(db, tenant, owner).Handle(new PostStockTransfer_Command
        {
            OperationKey = "w4-7-trf-" + Guid.NewGuid().ToString("N")[..12], FromKind = StockLocationKind.Shop, FromLocationId = s1.Id,
            ToKind = StockLocationKind.Shop, ToLocationId = s2.Id, Lines = new() { new StockTransferLineInput { ProductVariantId = variant.Id, Quantity = 4m } },
        }, default);
        Assert.True(moved.IsSuccess, moved.Error);
        var shift = await new OpenShift_Handler(db, tenant, owner, new NoAudit()).Handle(new OpenShift_Command { OpeningFloat = 0m, ShopId = s1.Id, CounterId = k1.Id }, default);
        Assert.True(shift.IsSuccess, shift.Error);
        var sale = await new CompleteSale_Handler(db, tenant, owner, new InvoiceNumberGenerator(db, tenant),
                new AuditLogService(db, tenant, owner, new HttpContextAccessor()), new StoreCreditService(db))
            .Handle(new CompleteSale_Command
            {
                Items = new() { new CompleteSaleLineInput { ProductVariantId = variant.Id, Quantity = 5m } },
                Payments = new() { new CompleteSalePaymentInput { PaymentMode = PaymentMode.UPI, Amount = 1250m, ReferenceNumber = "UPI-SYN-W47", Operator = "Demo owner" } },
            }, default);
        Assert.True(sale.IsSuccess, sale.Error);
        db.ChangeTracker.Clear();
        var saleItemId = await db.SaleItems.Where(i => i.SaleId == sale.Data!.SaleId).Select(i => i.Id).SingleAsync();

        async Task<Guid> Delivery(decimal qty)
        {
            db.ChangeTracker.Clear();
            var r = await new CreateDeliveryTask_Handler(db, tenant, owner, new NoAudit()).Handle(new CreateDeliveryTask_Command
            {
                SaleId = sale.Data!.SaleId, SupplyingKind = StockLocationKind.Shop, SupplyingLocationId = s2.Id,
                Lines = new() { new DeliveryLineInput { SaleItemId = saleItemId, Quantity = qty } },
            }, default);
            Assert.True(r.IsSuccess, r.Error);
            return r.Data!.DeliveryTaskId;
        }
        var delivered = await Delivery(3m);
        db.ChangeTracker.Clear();
        Assert.True((await new ChangeDelivery_Handler(db, tenant, owner, new NoAudit()).Handle(new ChangeDelivery_Command { DeliveryTaskId = delivered, Step = DeliveryStep.Delivered }, default)).IsSuccess);
        var pending = await Delivery(2m);
        db.ChangeTracker.Clear();
        Assert.True((await new ChangeDelivery_Handler(db, tenant, owner, new NoAudit()).Handle(new ChangeDelivery_Command { DeliveryTaskId = pending, Step = DeliveryStep.Failed, Text = "Site closed" }, default)).IsSuccess);

        return new Seeded(tenant, owner, manager, managerEmail, cashier, s1.Id, s2.Id, s3.Id, variant.Id, customer.Id, sale.Data!.SaleId, saleItemId, delivered, pending);
    }

    private static async Task<Dictionary<Guid, decimal>> PlacesAsync(BoutiqueDbContext db, Seeded s)
    {
        db.ChangeTracker.Clear();
        return await db.LocationStocks.AsNoTracking().Where(l => l.ProductVariantId == s.VariantId).ToDictionaryAsync(l => l.LocationId, l => l.QuantityOnHand);
    }

    private static async Task<Result<ProcessReturn_Response>> ReturnAsync(BoutiqueDbContext db, Seeded s, decimal qty, Guid? task = null, Guid? place = null)
    {
        db.ChangeTracker.Clear();
        return await new ProcessReturn_Handler(db, s.Tenant, s.Owner).Handle(new ProcessReturn_Command
        {
            OriginalSaleId = s.SaleId, ReturnReason = "Synthetic return",
            Items = new() { new ReturnItemInput { SaleItemId = s.SaleItemId, ReturnQuantity = qty } },
            DeliveryTaskId = task, ReturnLocationKind = place is null ? null : StockLocationKind.Shop, ReturnLocationId = place,
            OperationKey = "w4-7-ret-" + Guid.NewGuid().ToString("N")[..12],
        }, default);
    }

    [PostgreSqlC1Fact]
    public async Task A_return_of_delivered_goods_goes_back_to_the_supplying_place_once()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-7-return");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        Assert.Equal(new Dictionary<Guid, decimal> { [s.S1] = 4m, [s.S2] = 1m }, await PlacesAsync(db, s));

        // 2 of the 5 are still on the pending delivery: at most 3 can be returned; the pending delivery is not returnable.
        Assert.Equal(DeliveryReturnRules.PendingDelivery, (await ReturnAsync(db, s, 4m)).Code);
        Assert.Equal(DeliveryReturnRules.DeliveryMismatch, (await ReturnAsync(db, s, 1m, s.Pending)).Code);
        Assert.Equal(DeliveryErrors.CrossEntity, (await ReturnAsync(db, s, 1m, null, s.S3)).Code);

        var returned = await ReturnAsync(db, s, 2m, s.Delivered);
        Assert.True(returned.IsSuccess, returned.Error);
        db.ChangeTracker.Clear();
        var saleReturn = await db.SaleReturns.AsNoTracking().SingleAsync(r => r.Id == returned.Data!.SaleReturnId);
        Assert.Equal((s.Delivered, s.S2), (saleReturn.DeliveryTaskId!.Value, saleReturn.ReturnLocationId!.Value));
        // Back at S2 (the supplying place), not at S1; company stock and places stay equal.
        Assert.Equal(new Dictionary<Guid, decimal> { [s.S1] = 4m, [s.S2] = 3m }, await PlacesAsync(db, s));
        Assert.Equal(7m, (await db.InventoryStocks.AsNoTracking().SingleAsync(i => i.ProductVariantId == s.VariantId)).QuantityOnHand);
        // One refund reservation for the return's value (the refund itself is the normal return flow, once).
        var reserved = await (from r in db.RefundReservations join i in db.SaleReturnItems on r.SaleReturnItemId equals i.Id
                              where i.SaleReturnId == saleReturn.Id select r.ReservedAmount).ToListAsync();
        Assert.Equal(saleReturn.TotalRefundableAmount, reserved.Sum());

        // Delivery 1 gave out 3 and 2 came back: only 1 more can be returned against it (with the pending delivery
        // cancelled, 3 of the bill are free, so this is the delivery's own limit).
        db.ChangeTracker.Clear();
        Assert.True((await new ChangeDelivery_Handler(db, s.Tenant, s.Owner, new NoAudit()).Handle(new ChangeDelivery_Command { DeliveryTaskId = s.Pending, Step = DeliveryStep.Cancel, Text = "Customer collects at S1" }, default)).IsSuccess);
        Assert.Equal(DeliveryReturnRules.DeliveryMismatch, (await ReturnAsync(db, s, 2m, s.Delivered)).Code);
        Assert.Equal(3m, (await PlacesAsync(db, s))[s.S2]);
    }

    [PostgreSqlC1Fact]
    public async Task Over_limit_credit_needs_a_second_approver_bound_to_the_sale()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-7-credit");
        await using var db = new BoutiqueDbContext(options, s.Tenant);

        Task<Result<RequestCreditLimitToken_Response>> Ask(As who, string email, string pin, decimal amount)
        {
            db.ChangeTracker.Clear();
            return new RequestCreditLimitToken_Handler(db, s.Tenant, who, new PasswordHasher())
                .Handle(new RequestCreditLimitToken_Command { ManagerEmail = email, Pin = pin, CustomerId = s.CustomerId, CreditAmount = amount }, default);
        }
        Assert.Equal("credit_sale_forbidden", (await Ask(s.Cashier, s.ManagerEmail, Pin, 200m)).Code);
        Assert.Equal("credit_within_limit", (await Ask(s.Owner, s.ManagerEmail, Pin, 50m)).Code);
        Assert.Equal("approver_invalid", (await Ask(s.Manager, s.ManagerEmail, Pin, 200m)).Code);          // own sale
        Assert.Equal("approver_invalid", (await Ask(s.Owner, s.ManagerEmail, "1111", 200m)).Code);         // wrong PIN
        var wrongAmount = await Ask(s.Owner, s.ManagerEmail, Pin, 199m);
        Assert.True(wrongAmount.IsSuccess, wrongAmount.Error);
        var right = await Ask(s.Owner, s.ManagerEmail, Pin, 200m);
        Assert.True(right.IsSuccess, right.Error);
        Assert.Equal((1100m, 1000m), (right.Data!.BalanceAfterSale, right.Data.Limit));

        CompleteSale_Command CreditSale(Guid? token) => new()
        {
            IsCreditSale = true, CustomerId = s.CustomerId, CreditApprovalTokenId = token,
            Items = new() { new CompleteSaleLineInput { ProductVariantId = s.VariantId, Quantity = 1m } },
            Payments = new() { new CompleteSalePaymentInput { PaymentMode = PaymentMode.UPI, Amount = 50m, ReferenceNumber = "UPI-SYN-CR", Operator = "Demo owner" } },
        };
        async Task<Result<CompleteSale_Response>> Sell(Guid? token)
        {
            db.ChangeTracker.Clear();
            return await new CompleteSale_Handler(db, s.Tenant, s.Owner, new InvoiceNumberGenerator(db, s.Tenant),
                new AuditLogService(db, s.Tenant, s.Owner, new HttpContextAccessor()), new StoreCreditService(db)).Handle(CreditSale(token), default);
        }

        Assert.Equal("credit_limit_exceeded", (await Sell(null)).Code);
        Assert.Equal("credit_approval_invalid", (await Sell(wrongAmount.Data!.ApprovalTokenId)).Code);   // approved 199, sale puts 200 on credit
        var ok = await Sell(right.Data.ApprovalTokenId);
        Assert.True(ok.IsSuccess, ok.Error);
        db.ChangeTracker.Clear();
        Assert.NotNull((await db.ApprovalTokens.AsNoTracking().SingleAsync(t => t.Id == right.Data.ApprovalTokenId)).ConsumedAt);
        Assert.Equal(1100m, await db.CustomerLedgers.Where(l => l.CustomerId == s.CustomerId && l.State == CustomerLedgerState.Posted).SumAsync(l => l.AmountDelta));
        // The same approval cannot be used again.
        Assert.False((await Sell(right.Data.ApprovalTokenId)).IsSuccess);
    }

    [PostgreSqlC1Fact]
    public async Task The_exception_list_shows_failed_deliveries_and_customers_over_limit()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-7-exceptions");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        db.CustomerLedgers.Add(new CustomerLedger { TenantId = s.Tenant.TenantId, CustomerId = s.CustomerId, State = CustomerLedgerState.Posted, ReferenceType = "OpeningBalance", ReferenceId = Guid.NewGuid(), AmountDelta = 300m, BalanceAfter = 1200m, PostedAt = DateTime.UtcNow, ShopId = s.S1 });
        // W4 slice 9a (F-06): stock below zero at a godown of S1; its line must open that place and item.
        var godown = Guid.NewGuid();
        db.LocationStocks.Add(new LocationStock { TenantId = s.Tenant.TenantId, ProductVariantId = s.VariantId, LocationKind = StockLocationKind.Godown, LocationId = godown, ShopId = s.S1, QuantityOnHand = -2m, LastUpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        async Task<Result<List<ExceptionItem>>> List(As who, Guid? shop = null)
        {
            db.ChangeTracker.Clear();
            return await new GetExceptions_Handler(db, s.Tenant, who, new ShopScopeService(db, s.Tenant, who)).Handle(new GetExceptions_Query { ShopId = shop }, default);
        }
        var all = await List(s.Owner);
        Assert.True(all.IsSuccess, all.Error);
        var delivery = Assert.Single(all.Data!, x => x.Kind == "Delivery not done");
        Assert.Contains("Site closed", delivery.Detail);
        var credit = Assert.Single(all.Data!, x => x.Kind == "Customer over credit limit");
        Assert.Equal(200m, credit.Amount);
        var below = Assert.Single(all.Data!, x => x.Kind == "Stock below zero" && x.Amount == -2m);
        Assert.StartsWith($"/stock/by-place?place=Godown:{godown}&q=", below.Link);
        Assert.All(all.Data!, x => Assert.NotEqual(default, x.BusinessDate));

        Assert.Equal("exceptions_forbidden", (await List(s.Cashier)).Code);
        Assert.Equal("shop_not_allowed", (await List(s.Manager, s.S3)).Code);   // the manager can see S1 only
    }
}
