using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Features.Collections.GetOpenDues;
using BoutiquePOS.Application.Features.Collections.RecordCollection;
using BoutiquePOS.Application.Features.Returns.Common;
using BoutiquePOS.Application.Features.Returns.GetReturnQuote;
using BoutiquePOS.Application.Features.Returns.GetReturnById;
using BoutiquePOS.Application.Features.Returns.ProcessExchange;
using BoutiquePOS.Application.Features.Returns.ProcessReturn;
using BoutiquePOS.Application.Features.Shifts.OpenShift;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Customer;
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

// W5.1-0c (F-47; W5 review section 7, option A). Goods returned from a bill the customer has not fully paid first
// lower what the customer still owes on that bill; only money really received can be paid back:
//   - full credit bill of 2 x 118 (owes 236): returning 1 lowers the dues to 118, pays back nothing, completes;
//     after the customer pays 118, returning the other one pays back 118 (the money received), dues stay 0;
//   - part-paid bill (100 by UPI, 136 on credit): returning 1 lowers the dues by 118; returning the second lowers
//     the last 18 and pays back 100 - never more than was paid;
//   - the quote shows the same split before posting; open dues and the ledger agree; the bill is not changed;
//   - exchange of unpaid goods: the goods lower the dues; nothing becomes exchange credit, so the replacement is paid
//     for (no cash goes out for unpaid goods, and the replacement can later be returned only for what was paid).
// SYNTHETIC entities, shops, people, items, references and amounts only.
public class W5_1_CreditReturn_Tests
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

    private sealed record Seeded(TenantContext Tenant, As Owner, Guid Shop, Guid CustomerId, Guid Paint, Guid Brush);

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    // One entity, shop S1 with counter K1, the owner's shift open there. Paint 118 (incl. 18% GST), brush 59.
    // A customer with an approved credit limit of 1000 and nothing owed.
    private static async Task<Seeded> SeedAsync(DbContextOptions<BoutiqueDbContext> options, string label)
    {
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, label + "-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), "BoutiqueOwner");
        await using var db = new BoutiqueDbContext(options, tenant);
        db.Users.Add(new User { Id = owner.UserId, TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true });
        var entity = new LegalEntity { TenantId = tid, Name = "Synthetic Paints Pvt Ltd" };
        var s1 = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "S1", Name = "Synthetic shop" };
        var k1 = new Counter { TenantId = tid, ShopId = s1.Id, Code = "K1", Name = "Counter 1" };
        db.LegalEntities.Add(entity);
        db.Shops.Add(s1);
        db.Counters.Add(k1);
        var category = new Category { TenantId = tid, Name = "Synthetic paints" };
        var paintP = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic emulsion 1 L", ProductCode = "SYN-CR-P", HsnCode = "3209", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var brushP = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic brush", ProductCode = "SYN-CR-B", HsnCode = "9603", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var paint = new ProductVariant { TenantId = tid, ProductId = paintP.Id, Sku = "SYN-CR-P1", CostPrice = 60m, SellingPrice = 118m, IsActive = true };
        var brush = new ProductVariant { TenantId = tid, ProductId = brushP.Id, Sku = "SYN-CR-B1", CostPrice = 30m, SellingPrice = 59m, IsActive = true };
        db.Categories.Add(category);
        db.Products.AddRange(paintP, brushP);
        db.ProductVariants.AddRange(paint, brush);
        db.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = paint.Id, QuantityOnHand = 20m, LastUpdatedAt = DateTime.UtcNow });
        db.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = brush.Id, QuantityOnHand = 20m, LastUpdatedAt = DateTime.UtcNow });
        var customer = new Customer { TenantId = tid, Name = "Synthetic contractor", MobileNumber = "9" + Guid.NewGuid().ToString("N")[..9], IsActive = true };
        db.Customers.Add(customer);
        db.CreditLimitApprovals.Add(new CreditLimitApproval { TenantId = tid, CustomerId = customer.Id, RequestedAmount = 1000m, ApprovedAmount = 1000m, State = CreditLimitApprovalState.Approved, RequestedByUserId = owner.UserId, ApprovedByUserId = owner.UserId, ApprovedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var shift = await new OpenShift_Handler(db, tenant, owner, new NoAudit()).Handle(new OpenShift_Command { OpeningFloat = 0m, ShopId = s1.Id, CounterId = k1.Id }, default);
        Assert.True(shift.IsSuccess, shift.Error);
        return new Seeded(tenant, owner, s1.Id, customer.Id, paint.Id, brush.Id);
    }

    private static async Task<CompleteSale_Response> SellAsync(BoutiqueDbContext db, Seeded s, decimal qty, decimal upiPaid)
    {
        db.ChangeTracker.Clear();
        var r = await new CompleteSale_Handler(db, s.Tenant, s.Owner, new InvoiceNumberGenerator(db, s.Tenant),
                new AuditLogService(db, s.Tenant, s.Owner, new HttpContextAccessor()), new StoreCreditService(db))
            .Handle(new CompleteSale_Command
            {
                IsCreditSale = true, CustomerId = s.CustomerId,
                Items = new() { new CompleteSaleLineInput { ProductVariantId = s.Paint, Quantity = qty } },
                Payments = upiPaid > 0m
                    ? new() { new CompleteSalePaymentInput { PaymentMode = PaymentMode.UPI, Amount = upiPaid, ReferenceNumber = "UPI-SYN-CR-" + Guid.NewGuid().ToString("N")[..6], Operator = "Demo owner" } }
                    : new(),
                OperationKey = "w51-cr-sale-" + Guid.NewGuid().ToString("N")[..12],
            }, default);
        Assert.True(r.IsSuccess, r.Error);
        return r.Data!;
    }

    private static async Task<Guid> SaleItemAsync(BoutiqueDbContext db, Guid saleId)
    {
        db.ChangeTracker.Clear();
        return await db.SaleItems.AsNoTracking().Where(i => i.SaleId == saleId).Select(i => i.Id).SingleAsync();
    }

    private static async Task<ProcessReturn_Response> ReturnAsync(BoutiqueDbContext db, Seeded s, Guid saleId, Guid saleItemId, decimal qty)
    {
        db.ChangeTracker.Clear();
        var r = await new ProcessReturn_Handler(db, s.Tenant, s.Owner).Handle(new ProcessReturn_Command
        {
            OriginalSaleId = saleId, ReturnReason = "Synthetic return",
            Items = new() { new ReturnItemInput { SaleItemId = saleItemId, ReturnQuantity = qty } },
            OperationKey = "w51-cr-ret-" + Guid.NewGuid().ToString("N")[..12],
        }, default);
        Assert.True(r.IsSuccess, r.Error);
        return r.Data!;
    }

    private static async Task<decimal> OwedAsync(BoutiqueDbContext db, Seeded s)
    {
        db.ChangeTracker.Clear();
        return await db.CustomerLedgers.AsNoTracking()
            .Where(l => l.CustomerId == s.CustomerId && l.State == CustomerLedgerState.Posted).SumAsync(l => l.AmountDelta);
    }

    private static async Task<decimal> ReservedAsync(BoutiqueDbContext db, Guid saleReturnId)
    {
        db.ChangeTracker.Clear();
        return await (from r in db.RefundReservations.AsNoTracking()
                      join i in db.SaleReturnItems.AsNoTracking() on r.SaleReturnItemId equals i.Id
                      where i.SaleReturnId == saleReturnId
                      select r.ReservedAmount).SumAsync();
    }

    private static async Task<List<OpenDue>> OpenDuesAsync(BoutiqueDbContext db, Seeded s)
    {
        db.ChangeTracker.Clear();
        var r = await new GetOpenDues_Handler(db, s.Tenant).Handle(new GetOpenDues_Query { CustomerId = s.CustomerId }, default);
        Assert.True(r.IsSuccess, r.Error);
        return r.Data!;
    }

    [PostgreSqlC1Fact]
    public async Task A_return_on_an_unpaid_credit_bill_lowers_the_dues_and_pays_back_only_money_received()
    {
        var options = Options();
        var s = await SeedAsync(options, "w51-cr-full");
        await using var db = new BoutiqueDbContext(options, s.Tenant);

        // 2 x 118 wholly on credit: the customer owes 236.
        var sale = await SellAsync(db, s, 2m, 0m);
        var itemId = await SaleItemAsync(db, sale.SaleId);
        Assert.Equal(236m, await OwedAsync(db, s));

        // The quote already shows the split.
        db.ChangeTracker.Clear();
        var quote = await new GetReturnQuote_Handler(db, s.Tenant, s.Owner).Handle(new GetReturnQuote_Query
        {
            OriginalSaleId = sale.SaleId, Items = new() { new ReturnItemInput { SaleItemId = itemId, ReturnQuantity = 1m } },
        }, default);
        Assert.True(quote.IsSuccess, quote.Error);
        Assert.Equal((118m, 118m, 0m), (quote.Data!.TotalRefundable, quote.Data.DuesLowered, quote.Data.MoneyRefundable));

        // Return 1: the dues drop to 118, no money is paid back, the return is complete, nothing to settle.
        var first = await ReturnAsync(db, s, sale.SaleId, itemId, 1m);
        Assert.Equal((118m, 118m, 0m), (first.TotalRefundableAmount, first.DuesLowered, first.MoneyRefundable));
        Assert.Equal(ReturnStatus.Completed, first.Status);
        Assert.Equal(0m, await ReservedAsync(db, first.SaleReturnId));
        Assert.Equal(118m, await OwedAsync(db, s));
        db.ChangeTracker.Clear();
        var lowering = await db.CustomerLedgers.AsNoTracking().SingleAsync(l => l.ReferenceType == CreditReturnRule.LedgerReferenceType && l.ReferenceId == first.SaleReturnId);
        Assert.Equal(-118m, lowering.AmountDelta);
        Assert.Equal(s.Shop, lowering.ShopId);
        var due = Assert.Single(await OpenDuesAsync(db, s));
        Assert.Equal((236m, 118m), (due.Amount, due.Open));
        // The bill and its due are not changed.
        db.ChangeTracker.Clear();
        Assert.Equal(236m, await db.CustomerLedgers.AsNoTracking().Where(l => l.ReferenceType == "Sale" && l.ReferenceId == sale.SaleId).SumAsync(l => l.AmountDelta));
        Assert.Equal(236m, (await db.Sales.AsNoTracking().SingleAsync(x => x.Id == sale.SaleId)).GrandTotal);
        // W5.1-4: the return's detail shows the split (goods 118 = dues lowered 118 + money back 0).
        db.ChangeTracker.Clear();
        var detail = await new GetReturnById_Handler(db, s.Tenant, new RefundReservationAttemptTracker(db.Database.GetConnectionString()!))
            .Handle(new GetReturnById_Query { ReturnId = first.SaleReturnId }, default);
        Assert.True(detail.IsSuccess, detail.Error);
        Assert.Equal((118m, 118m, 0m), (detail.Data!.TotalRefundableAmount, detail.Data.DuesLowered, detail.Data.MoneyRefundable));

        // The customer pays the 118 still owed (UPI, oldest due first): nothing is open any more.
        db.ChangeTracker.Clear();
        var paid = await new RecordCollection_Handler(db, s.Tenant, s.Owner, new NoAudit()).Handle(new RecordCollection_Command
        {
            CustomerId = s.CustomerId, Amount = 118m, PaymentMode = PaymentMode.UPI, ReferenceNumber = "UPI-SYN-COL-" + Guid.NewGuid().ToString("N")[..6],
            IdempotencyKey = Guid.NewGuid(), ShopId = s.Shop,
        }, default);
        Assert.True(paid.IsSuccess, paid.Error);
        Assert.Equal(0m, await OwedAsync(db, s));
        Assert.Empty(await OpenDuesAsync(db, s));

        // Return the second one: nothing is owed, so the 118 received can be paid back; the dues stay 0.
        var second = await ReturnAsync(db, s, sale.SaleId, itemId, 1m);
        Assert.Equal((118m, 0m, 118m), (second.TotalRefundableAmount, second.DuesLowered, second.MoneyRefundable));
        Assert.Equal(ReturnStatus.Pending, second.Status);
        Assert.Equal(118m, await ReservedAsync(db, second.SaleReturnId));
        Assert.Equal(0m, await OwedAsync(db, s));
    }

    [PostgreSqlC1Fact]
    public async Task A_part_paid_bill_pays_back_at_most_what_was_paid()
    {
        var options = Options();
        var s = await SeedAsync(options, "w51-cr-part");
        await using var db = new BoutiqueDbContext(options, s.Tenant);

        // 236: 100 paid by UPI at the counter, 136 on credit.
        var sale = await SellAsync(db, s, 2m, 100m);
        var itemId = await SaleItemAsync(db, sale.SaleId);
        Assert.Equal(136m, await OwedAsync(db, s));

        var first = await ReturnAsync(db, s, sale.SaleId, itemId, 1m);
        Assert.Equal((118m, 0m), (first.DuesLowered, first.MoneyRefundable));
        Assert.Equal(18m, await OwedAsync(db, s));

        var second = await ReturnAsync(db, s, sale.SaleId, itemId, 1m);
        Assert.Equal((18m, 100m), (second.DuesLowered, second.MoneyRefundable));
        Assert.Equal(100m, await ReservedAsync(db, second.SaleReturnId));
        Assert.Equal(0m, await OwedAsync(db, s));
        // Money back over both returns = 100 = money received for the bill.
        Assert.Equal(100m, await ReservedAsync(db, first.SaleReturnId) + await ReservedAsync(db, second.SaleReturnId));
    }

    [PostgreSqlC1Fact]
    public async Task An_exchange_of_unpaid_goods_lowers_the_dues_and_gives_no_exchange_credit()
    {
        var options = Options();
        var s = await SeedAsync(options, "w51-cr-exch");
        await using var db = new BoutiqueDbContext(options, s.Tenant);

        var sale = await SellAsync(db, s, 2m, 0m);
        var itemId = await SaleItemAsync(db, sale.SaleId);

        async Task<Result<ProcessExchange_Response>> Exchange(List<CompleteSalePaymentInput> pay, PaymentMode? leftover = null)
        {
            db.ChangeTracker.Clear();
            return await new ProcessExchange_Handler(db, s.Tenant, s.Owner, new InvoiceNumberGenerator(db, s.Tenant),
                    new AuditLogService(db, s.Tenant, s.Owner, new HttpContextAccessor()), new StoreCreditService(db))
                .Handle(new ProcessExchange_Command
                {
                    OriginalSaleId = sale.SaleId, ReturnReason = "Synthetic exchange",
                    ReturnItems = new() { new ReturnItemInput { SaleItemId = itemId, ReturnQuantity = 1m } },
                    ReplacementProductVariantId = s.Brush, ReplacementQuantity = 1m,
                    Payments = pay, LeftoverRefundMode = leftover, LeftoverReferenceNumber = leftover == PaymentMode.UPI ? "UPI-SYN-LO" : null,
                    OperationKey = "w51-cr-exch-" + Guid.NewGuid().ToString("N")[..12],
                }, default);
        }

        // Before the fix the unpaid paint (118) paid for the brush (59) and 59 went back in cash. Now the paint only
        // lowers the dues, so a leftover cash refund is refused and the brush must be paid for.
        Assert.False((await Exchange(new(), PaymentMode.Cash)).IsSuccess);
        var ok = await Exchange(new() { new CompleteSalePaymentInput { PaymentMode = PaymentMode.UPI, Amount = 59m, ReferenceNumber = "UPI-SYN-EX-" + Guid.NewGuid().ToString("N")[..6], Operator = "Demo owner" } });
        Assert.True(ok.IsSuccess, ok.Error);
        Assert.Equal((118m, 0m, 0m, 59m), (ok.Data!.DuesLowered, ok.Data.ExchangeCreditApplied, ok.Data.AmountRefundedToCustomer, ok.Data.AmountCustomerPaid));
        Assert.Equal(118m, await OwedAsync(db, s));
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.RefundTransactions.AsNoTracking().CountAsync(t => t.SaleReturnId == ok.Data.SaleReturnId));
    }
}
