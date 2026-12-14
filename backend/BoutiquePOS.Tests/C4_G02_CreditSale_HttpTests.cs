// C4 final run (09 Dec 2026) — G-02 credit sale, maintainer decision "APPROVED
// FOR IMPLEMENTATION". Before this file no test executed CompleteSale with
// IsCreditSale = true (CreditSale_Completion_Tests are read-only by design);
// these run the real API end to end: auth -> validator -> CompleteSale ->
// SalePostingService -> PostgreSQL.
//
// Fixture: one variant, selling 100, GST 18% exclusive -> one unit = 118.00.

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class C4_G02_CreditSale_HttpTests : IClassFixture<SecurityApiFactory>
{
    private readonly SecurityApiFactory _factory;
    public C4_G02_CreditSale_HttpTests(SecurityApiFactory factory) => _factory = factory;

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        Assert.True(string.Equals("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database,
            StringComparison.OrdinalIgnoreCase), "Integration tests must use boutiquepos_c1.");
        var t = new TenantContext();
        t.SetTenant(tenantId, "g02");
        return new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs!).Options, t);
    }

    private sealed record Shop(Guid TenantId, Guid OwnerId, Guid CashierId, Guid VariantId,
        Guid CustomerWithLimit, Guid CustomerNoLimit);

    private static async Task<Shop> SeedShop(decimal limit = 500m, decimal stock = 10m)
    {
        var tenantId = Guid.NewGuid();
        var slug = "g02-" + tenantId.ToString("N")[..10];
        await using var db = NewDb(tenantId);
        db.Tenants.Add(new Tenant { Id = tenantId, Name = "G02 " + slug, Slug = slug, IsActive = true });
        var owner = new User { TenantId = tenantId, Email = $"owner-{Guid.NewGuid():N}@g02.example", PasswordHash = "x",
            FullName = "G02 Owner", Role = UserRole.BoutiqueOwner, IsActive = true };
        var cashier = new User { TenantId = tenantId, Email = $"cashier-{Guid.NewGuid():N}@g02.example", PasswordHash = "x",
            FullName = "G02 Cashier", Role = UserRole.Cashier, IsActive = true };
        db.Users.AddRange(owner, cashier);

        var sfx = Guid.NewGuid().ToString("N")[..8];
        var cat = new Category { TenantId = tenantId, Name = "G02Cat-" + sfx };
        var prod = new Product { TenantId = tenantId, Name = "G02Prod-" + sfx, ProductCode = "G02-" + sfx,
            CategoryId = cat.Id, HsnCode = "6109", GstRate = 18m, IsTaxInclusive = false, IsActive = true };
        var variant = new ProductVariant { TenantId = tenantId, ProductId = prod.Id, Sku = "G02-SKU-" + sfx,
            CostPrice = 60m, SellingPrice = 100m, IsActive = true };
        db.Categories.Add(cat); db.Products.Add(prod); db.ProductVariants.Add(variant);
        db.InventoryStocks.Add(new InventoryStock { TenantId = tenantId, ProductVariantId = variant.Id,
            QuantityOnHand = stock, AverageCost = 60m, TotalCostValue = stock * 60m, LastUpdatedAt = DateTime.UtcNow });

        var withLimit = new Customer { TenantId = tenantId, Name = "G02 Credit Customer",
            MobileNumber = "9" + Guid.NewGuid().ToString("N")[..9], IsActive = true };
        var noLimit = new Customer { TenantId = tenantId, Name = "G02 Cash Customer",
            MobileNumber = "8" + Guid.NewGuid().ToString("N")[..9], IsActive = true };
        db.Customers.AddRange(withLimit, noLimit);
        await db.SaveChangesAsync();

        var now = DateTime.UtcNow;
        db.CreditLimitApprovals.Add(new CreditLimitApproval
        {
            TenantId = tenantId, CustomerId = withLimit.Id, RequestedAmount = limit, ApprovedAmount = limit,
            State = CreditLimitApprovalState.Approved, RequestedAt = now, RequestedByUserId = owner.Id,
            ApprovedAt = now, ApprovedByUserId = Guid.NewGuid(), CreatedAt = now,
        });
        await db.SaveChangesAsync();
        await TestShifts.EnsureOpenAsync(db, tenantId, owner.Id, 500m);
        return new Shop(tenantId, owner.Id, cashier.Id, variant.Id, withLimit.Id, noLimit.Id);
    }

    private HttpClient Client(Guid userId, string role, Guid tenantId)
    {
        string token;
        using (var scope = _factory.Services.CreateScope())
            token = scope.ServiceProvider.GetRequiredService<IJwtService>()
                .GenerateToken(userId, $"{userId:N}@g02.example", role, tenantId);
        var c = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    private static Task<HttpResponseMessage> Sale(HttpClient c, object body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/sales") { Content = JsonContent.Create(body) };
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        return c.SendAsync(req);
    }

    private static object[] OneUnit(Guid variantId) => new object[] { new { productVariantId = variantId, quantity = 1 } };

    private static async Task<decimal> Exposure(BoutiqueDbContext db, Guid tenantId, Guid customerId) =>
        await db.CustomerLedgers.IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId && l.CustomerId == customerId && l.State == CustomerLedgerState.Posted)
            .SumAsync(l => (decimal?)l.AmountDelta) ?? 0m;

    [PostgreSqlC1Fact]
    public async Task FullCreditSale_ByOwner_PostsSaleStockAndReceivable_WithNoTenderAndNoCash()
    {
        var s = await SeedShop();
        var owner = Client(s.OwnerId, "BoutiqueOwner", s.TenantId);

        var res = await Sale(owner, new
        {
            customerId = s.CustomerWithLimit, isCreditSale = true,
            items = OneUnit(s.VariantId), payments = Array.Empty<object>(), acknowledgedGrandTotal = 118m,
        });
        Assert.True(res.IsSuccessStatusCode, $"{(int)res.StatusCode} {await res.Content.ReadAsStringAsync()}");

        await using var db = NewDb(s.TenantId);
        var sale = await db.Sales.IgnoreQueryFilters().SingleAsync(x => x.TenantId == s.TenantId);
        Assert.Equal(118m, sale.GrandTotal);
        Assert.Equal(18m, sale.GstTotal);
        Assert.Equal(s.CustomerWithLimit, sale.CustomerId);

        var payment = await db.Payments.IgnoreQueryFilters().SingleAsync(p => p.SaleId == sale.Id);
        Assert.Equal(0m, payment.TotalAmount);                                   // money received
        Assert.False(await db.PaymentSplits.IgnoreQueryFilters().AnyAsync(p => p.PaymentId == payment.Id)); // no tender, no cash

        var ledger = await db.CustomerLedgers.IgnoreQueryFilters()
            .SingleAsync(l => l.TenantId == s.TenantId && l.ReferenceType == "Sale" && l.ReferenceId == sale.Id);
        Assert.Equal(118m, ledger.AmountDelta);
        Assert.Equal(CustomerLedgerState.Posted, ledger.State);
        Assert.Equal(118m, await Exposure(db, s.TenantId, s.CustomerWithLimit));

        var stock = await db.InventoryStocks.IgnoreQueryFilters().SingleAsync(x => x.ProductVariantId == s.VariantId);
        Assert.Equal(9m, stock.QuantityOnHand);
    }

    [PostgreSqlC1Fact]
    public async Task PartCreditSale_CashPortionIsTender_RestIsReceivable()
    {
        var s = await SeedShop();
        var owner = Client(s.OwnerId, "BoutiqueOwner", s.TenantId);

        var res = await Sale(owner, new
        {
            customerId = s.CustomerWithLimit, isCreditSale = true, items = OneUnit(s.VariantId),
            payments = new[] { new { paymentMode = "Cash", amount = 18m, cashReceived = 20m, cashApplied = 18m, changeGiven = 2m } },
            acknowledgedGrandTotal = 118m,
        });
        Assert.True(res.IsSuccessStatusCode, $"{(int)res.StatusCode} {await res.Content.ReadAsStringAsync()}");

        await using var db = NewDb(s.TenantId);
        var sale = await db.Sales.IgnoreQueryFilters().SingleAsync(x => x.TenantId == s.TenantId);
        var payment = await db.Payments.IgnoreQueryFilters().SingleAsync(p => p.SaleId == sale.Id);
        Assert.Equal(18m, payment.TotalAmount);
        var split = await db.PaymentSplits.IgnoreQueryFilters().SingleAsync(p => p.PaymentId == payment.Id);
        Assert.Equal(PaymentMode.Cash, split.PaymentMode);
        Assert.Equal(18m, split.Amount);
        Assert.Equal(100m, await Exposure(db, s.TenantId, s.CustomerWithLimit));
        Assert.NotNull(sale.ShiftId);                                            // cash part attributed to the shift
    }

    [PostgreSqlC1Fact]
    public async Task OverLimit_IsBlocked_AndNothingPosts()
    {
        var s = await SeedShop(limit: 100m);
        var owner = Client(s.OwnerId, "BoutiqueOwner", s.TenantId);

        var res = await Sale(owner, new
        {
            customerId = s.CustomerWithLimit, isCreditSale = true,
            items = OneUnit(s.VariantId), payments = Array.Empty<object>(), acknowledgedGrandTotal = 118m,
        });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("credit_limit_exceeded", await res.Content.ReadAsStringAsync());

        await using var db = NewDb(s.TenantId);
        Assert.False(await db.Sales.IgnoreQueryFilters().AnyAsync(x => x.TenantId == s.TenantId));
        Assert.Equal(0m, await Exposure(db, s.TenantId, s.CustomerWithLimit));
        Assert.Equal(10m, (await db.InventoryStocks.IgnoreQueryFilters().SingleAsync(x => x.ProductVariantId == s.VariantId)).QuantityOnHand);
    }

    [PostgreSqlC1Fact]
    public async Task CustomerWithoutApprovedLimit_AndNoCustomer_AreRefused()
    {
        var s = await SeedShop();
        var owner = Client(s.OwnerId, "BoutiqueOwner", s.TenantId);

        var noLimit = await Sale(owner, new
        {
            customerId = s.CustomerNoLimit, isCreditSale = true,
            items = OneUnit(s.VariantId), payments = Array.Empty<object>(), acknowledgedGrandTotal = 118m,
        });
        Assert.Equal(HttpStatusCode.BadRequest, noLimit.StatusCode);
        Assert.Contains("approved credit limit", await noLimit.Content.ReadAsStringAsync());

        var noCustomer = await Sale(owner, new
        {
            isCreditSale = true, items = OneUnit(s.VariantId), payments = Array.Empty<object>(), acknowledgedGrandTotal = 118m,
        });
        Assert.Equal(HttpStatusCode.BadRequest, noCustomer.StatusCode);
        Assert.Contains("identified customer", await noCustomer.Content.ReadAsStringAsync());

        await using var db = NewDb(s.TenantId);
        Assert.False(await db.Sales.IgnoreQueryFilters().AnyAsync(x => x.TenantId == s.TenantId));
    }

    [PostgreSqlC1Fact]
    public async Task Cashier_CreditSale_Is403_EvenForAnApprovedCustomer()
    {
        var s = await SeedShop();
        var cashier = Client(s.CashierId, "Cashier", s.TenantId);

        var res = await Sale(cashier, new
        {
            customerId = s.CustomerWithLimit, isCreditSale = true,
            items = OneUnit(s.VariantId), payments = Array.Empty<object>(), acknowledgedGrandTotal = 118m,
        });
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);

        await using var db = NewDb(s.TenantId);
        Assert.False(await db.Sales.IgnoreQueryFilters().AnyAsync(x => x.TenantId == s.TenantId));
    }

    [PostgreSqlC1Fact]
    public async Task OrdinarySale_StillRequiresAPayment()
    {
        var s = await SeedShop();
        var owner = Client(s.OwnerId, "BoutiqueOwner", s.TenantId);

        var res = await Sale(owner, new
        {
            customerId = s.CustomerWithLimit, isCreditSale = false,
            items = OneUnit(s.VariantId), payments = Array.Empty<object>(), acknowledgedGrandTotal = 118m,
        });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("At least one payment is required", await res.Content.ReadAsStringAsync());
    }

    [PostgreSqlC1Fact]
    public async Task CreditDoesNotCountAsDrawerCash()
    {
        var s = await SeedShop();
        var owner = Client(s.OwnerId, "BoutiqueOwner", s.TenantId);
        Assert.True((await Sale(owner, new
        {
            customerId = s.CustomerWithLimit, isCreditSale = true, items = OneUnit(s.VariantId),
            payments = new[] { new { paymentMode = "Cash", amount = 18m, cashReceived = 18m, cashApplied = 18m, changeGiven = 0m } },
            acknowledgedGrandTotal = 118m,
        })).IsSuccessStatusCode);

        await using var db = NewDb(s.TenantId);
        var shiftId = (await db.Sales.IgnoreQueryFilters().SingleAsync(x => x.TenantId == s.TenantId)).ShiftId!.Value;
        var svc = new BoutiquePOS.Application.Features.Reconciliation.Daily.DailyReconciliationService(
            db, new TenantContextStub(s.TenantId));
        Assert.Equal(500m + 18m, await svc.ComputeExpectedCashAsync(shiftId, CancellationToken.None)); // only the cash part
    }

    private sealed class TenantContextStub : ITenantContext
    {
        public TenantContextStub(Guid id) => TenantId = id;
        public Guid TenantId { get; }
        public string TenantSlug => "g02";
        public bool IsResolved => true;
    }
}
