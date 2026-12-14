// C4 P0-5 (DEC-06 #7) regression tests: void of a posted sale - manager
// authorisation bound to sale + total + reason, auditable reversal, window =
// while the sale's shift is open (owner decision 18 Nov 2026), whole-sale only.

using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Features.Billing.VoidSale;
using BoutiquePOS.Application.Features.Reconciliation.Daily;
using BoutiquePOS.Application.Features.Returns.Common;
using BoutiquePOS.Application.Features.Returns.ProcessReturn;
using BoutiquePOS.Application.Features.Shifts.Close;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Entities.Tax;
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

public class C4_P0_5_SaleVoid_Tests
{
    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "Cashier";
    }

    private sealed class NoopAudit : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description,
            Guid? entityId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description,
            Guid? entityId = null) { }
    }

    private const string Reason = "Wrong item scanned";

    private static (BoutiqueDbContext Db, TenantContext Tenant) NewDb()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        Assert.True(string.Equals("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database,
            StringComparison.OrdinalIgnoreCase), "Integration tests must use boutiquepos_c1.");
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "c4-void-" + tid.ToString("N")[..8]);
        return (new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs!).Options, tenant), tenant);
    }

    /// Seeds a variant (price 100, stock 10 at average cost 60), opens the cashier's
    /// shift with float 100, and posts a cash sale of 1 unit (100).
    private static async Task<(Guid SaleId, Guid VariantId, Guid ShiftId)> SeedCashSale(
        BoutiqueDbContext db, TenantContext tenant, TestUserContext user)
    {
        var tid = tenant.TenantId;
        var cat = new Category { TenantId = tid, Name = "V-" + Guid.NewGuid().ToString("N")[..6], IsActive = true };
        db.Categories.Add(cat);
        var prod = new Product
        {
            TenantId = tid, Name = "Void Widget", ProductCode = "V-" + Guid.NewGuid().ToString("N")[..6],
            CategoryId = cat.Id, GstRate = 0m, IsTaxInclusive = false, IsActive = true,
        };
        db.Products.Add(prod);
        var variant = new ProductVariant
        {
            TenantId = tid, ProductId = prod.Id, Sku = "V-" + Guid.NewGuid().ToString("N")[..8],
            CostPrice = 60m, SellingPrice = 100m, IsActive = true,
        };
        db.ProductVariants.Add(variant);
        db.InventoryStocks.Add(new InventoryStock
        {
            TenantId = tid, ProductVariantId = variant.Id, QuantityOnHand = 10m,
            AverageCost = 60m, TotalCostValue = 600m, LastUpdatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var shiftId = await TestShifts.EnsureOpenAsync(db, tid, user.UserId, 100m);
        var handler = new CompleteSale_Handler(db, tenant, user, new InvoiceNumberGenerator(db, tenant),
            new AuditLogService(db, tenant, user, new HttpContextAccessor()), new StoreCreditService(db));
        var r = await handler.Handle(new CompleteSale_Command
        {
            Items = new() { new() { ProductVariantId = variant.Id, Quantity = 1 } },
            Payments = new() { new() { PaymentMode = PaymentMode.Cash, Amount = 100m, CashReceived = 100m, CashApplied = 100m, ChangeGiven = 0m } },
            AcknowledgedGrandTotal = 100m,
        }, CancellationToken.None);
        Assert.True(r.IsSuccess, r.Error);
        db.ChangeTracker.Clear();
        return (r.Data!.SaleId, variant.Id, shiftId);
    }

    private static async Task<Guid> SeedVoidToken(BoutiqueDbContext db, Guid tid, Guid cashierId, Guid saleId, decimal total, string reason)
    {
        var token = new ApprovalToken
        {
            TenantId = tid, Purpose = ApprovalPurpose.Void, CashierUserId = cashierId, ManagerUserId = Guid.NewGuid(),
            IssuedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddSeconds(60),
            ApprovedPayloadHash = ApprovalPayloadHasher.ComputeSaleVoidHash(saleId, total, reason),
        };
        db.ApprovalTokens.Add(token);
        await db.SaveChangesAsync();
        return token.Id;
    }

    private static VoidSale_Handler VoidHandler(BoutiqueDbContext db, TenantContext tenant, TestUserContext user)
        => new(db, tenant, user, new StoreCreditService(db), new AuditLogService(db, tenant, user, new HttpContextAccessor()));

    [PostgreSqlC1Fact]
    public async Task Void_CashSale_ReversesStockCostAndCash_RecordsAndAudits()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        var user = new TestUserContext();
        var (saleId, variantId, shiftId) = await SeedCashSale(db, tenant, user);
        var recon = new DailyReconciliationService(db, tenant);
        Assert.Equal(200m, await recon.ComputeExpectedCashAsync(shiftId, CancellationToken.None));

        var tokenId = await SeedVoidToken(db, tenant.TenantId, user.UserId, saleId, 100m, Reason);
        var r = await VoidHandler(db, tenant, user).Handle(
            new VoidSale_Command { SaleId = saleId, Reason = Reason, ApprovalTokenId = tokenId }, CancellationToken.None);

        Assert.True(r.IsSuccess, r.Error);
        Assert.Equal(100m, r.Data!.CashReturned);
        db.ChangeTracker.Clear();

        var sale = await db.Sales.AsNoTracking().FirstAsync(s => s.Id == saleId);
        Assert.NotNull(sale.VoidedAt);
        var record = await db.SaleVoids.AsNoTracking().FirstAsync(v => v.SaleId == saleId);
        Assert.Equal(Reason, record.Reason);
        Assert.Equal(tokenId, record.ApprovalTokenId);
        Assert.Equal(shiftId, record.ShiftId);

        var stock = await db.InventoryStocks.AsNoTracking().FirstAsync(s => s.ProductVariantId == variantId);
        Assert.Equal(10m, stock.QuantityOnHand);
        Assert.Equal(60m, stock.AverageCost);
        Assert.True(await db.InventoryLedger.AnyAsync(l => l.ProductVariantId == variantId
            && l.MovementType == MovementType.SaleVoid && l.QuantityChange == 1m && l.UnitCost == 60m));

        var token = await db.ApprovalTokens.AsNoTracking().FirstAsync(t => t.Id == tokenId);
        Assert.NotNull(token.ConsumedAt);
        Assert.Equal(saleId, token.ReferenceEntityId);
        Assert.True(await db.AuditLogs.IgnoreQueryFilters().AnyAsync(a =>
            a.TenantId == tenant.TenantId && a.Action == AuditAction.SaleVoided && a.EntityId == saleId));

        // The drawer nets to zero: the sale's 100 came in and went back out.
        Assert.Equal(100m, await recon.ComputeExpectedCashAsync(shiftId, CancellationToken.None));

        var businessDate = (await db.Shifts.AsNoTracking().FirstAsync(s => s.Id == shiftId)).BusinessDate;
        var report = await recon.GetDailyReconciliationAsync(businessDate, tenant.TenantId, CancellationToken.None);
        Assert.Equal(0m, report.CashSales);
        Assert.Equal(0m, report.SalesGross);
        Assert.Equal(1m, report.VoidedSalesCount);
        Assert.Equal(100m, report.VoidedSalesGross);
        Assert.Equal(100m, report.ExpectedCash);
    }

    [PostgreSqlC1Fact]
    public async Task Void_WithoutValidApproval_IsRefused_NothingChanges()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        var user = new TestUserContext();
        var (saleId, variantId, _) = await SeedCashSale(db, tenant, user);

        var noToken = await VoidHandler(db, tenant, user).Handle(
            new VoidSale_Command { SaleId = saleId, Reason = Reason, ApprovalTokenId = Guid.NewGuid() }, CancellationToken.None);
        Assert.False(noToken.IsSuccess);
        Assert.Equal(SaleVoidRules.ApprovalRequired, noToken.Code);
        db.ChangeTracker.Clear();

        // Approved for a different reason: the approval is bound to the reason text.
        var tokenId = await SeedVoidToken(db, tenant.TenantId, user.UserId, saleId, 100m, "Customer changed mind");
        var otherReason = await VoidHandler(db, tenant, user).Handle(
            new VoidSale_Command { SaleId = saleId, Reason = Reason, ApprovalTokenId = tokenId }, CancellationToken.None);
        Assert.False(otherReason.IsSuccess);
        Assert.Equal(SaleVoidRules.ApprovalInvalid, otherReason.Code);
        db.ChangeTracker.Clear();

        // Token issued to someone else.
        var foreignToken = await SeedVoidToken(db, tenant.TenantId, Guid.NewGuid(), saleId, 100m, Reason);
        var otherUser = await VoidHandler(db, tenant, user).Handle(
            new VoidSale_Command { SaleId = saleId, Reason = Reason, ApprovalTokenId = foreignToken }, CancellationToken.None);
        Assert.False(otherUser.IsSuccess);
        Assert.Equal(SaleVoidRules.ApprovalInvalid, otherUser.Code);
        db.ChangeTracker.Clear();

        Assert.Null((await db.Sales.AsNoTracking().FirstAsync(s => s.Id == saleId)).VoidedAt);
        Assert.False(await db.SaleVoids.AnyAsync(v => v.SaleId == saleId));
        Assert.Equal(9m, (await db.InventoryStocks.AsNoTracking().FirstAsync(s => s.ProductVariantId == variantId)).QuantityOnHand);
    }

    [PostgreSqlC1Fact]
    public async Task Void_AfterShiftClosed_IsRefused()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        var user = new TestUserContext();
        var (saleId, _, shiftId) = await SeedCashSale(db, tenant, user);
        var close = await new CloseShift_Handler(db, tenant, user, new NoopAudit(), new DailyReconciliationService(db, tenant))
            .Handle(new CloseShift_Command { ShiftId = shiftId, CountedCash = 200m }, CancellationToken.None);
        Assert.True(close.IsSuccess, close.Error);
        db.ChangeTracker.Clear();

        var tokenId = await SeedVoidToken(db, tenant.TenantId, user.UserId, saleId, 100m, Reason);
        var r = await VoidHandler(db, tenant, user).Handle(
            new VoidSale_Command { SaleId = saleId, Reason = Reason, ApprovalTokenId = tokenId }, CancellationToken.None);

        Assert.False(r.IsSuccess);
        Assert.Equal(SaleVoidRules.WindowClosed, r.Code);
        // The refusal happens before the token is touched, so it can still be used elsewhere until expiry.
        Assert.Null((await db.ApprovalTokens.AsNoTracking().FirstAsync(t => t.Id == tokenId)).ConsumedAt);
    }

    [PostgreSqlC1Fact]
    public async Task Void_AfterAReturn_IsRefused()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        var user = new TestUserContext();
        var (saleId, _, _) = await SeedCashSale(db, tenant, user);
        db.SaleReturns.Add(new SaleReturn
        {
            TenantId = tenant.TenantId, OriginalSaleId = saleId, ReturnDate = DateTime.UtcNow,
            ReturnReason = "seed", TotalRefundableAmount = 0m, ProcessedByUserId = user.UserId,
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var tokenId = await SeedVoidToken(db, tenant.TenantId, user.UserId, saleId, 100m, Reason);
        var r = await VoidHandler(db, tenant, user).Handle(
            new VoidSale_Command { SaleId = saleId, Reason = Reason, ApprovalTokenId = tokenId }, CancellationToken.None);

        Assert.False(r.IsSuccess);
        Assert.Equal(SaleVoidRules.HasReturns, r.Code);
    }

    [PostgreSqlC1Fact]
    public async Task VoidedSale_CannotBeVoidedAgain_NorReturned()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        var user = new TestUserContext();
        var (saleId, _, _) = await SeedCashSale(db, tenant, user);
        var first = await VoidHandler(db, tenant, user).Handle(new VoidSale_Command
        {
            SaleId = saleId, Reason = Reason,
            ApprovalTokenId = await SeedVoidToken(db, tenant.TenantId, user.UserId, saleId, 100m, Reason),
        }, CancellationToken.None);
        Assert.True(first.IsSuccess, first.Error);
        db.ChangeTracker.Clear();

        var second = await VoidHandler(db, tenant, user).Handle(new VoidSale_Command
        {
            SaleId = saleId, Reason = Reason,
            ApprovalTokenId = await SeedVoidToken(db, tenant.TenantId, user.UserId, saleId, 100m, Reason),
        }, CancellationToken.None);
        Assert.False(second.IsSuccess);
        Assert.Equal(SaleVoidRules.AlreadyVoided, second.Code);
        db.ChangeTracker.Clear();

        var sale = await db.Sales.Include(s => s.Items).AsNoTracking().FirstAsync(s => s.Id == saleId);
        var quote = await ReturnQuoteBuilder.BuildAsync(db, tenant.TenantId, sale,
            new[] { new ReturnItemInput { SaleItemId = sale.Items.First().Id, ReturnQuantity = 1m } },
            CancellationToken.None);
        Assert.False(quote.IsSuccess);
        Assert.Contains("voided", quote.Error, StringComparison.OrdinalIgnoreCase);
    }

    [PostgreSqlC1Fact]
    public async Task Void_WhenCustomerCreditHasBeenCollected_IsRefused()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        var user = new TestUserContext();
        var (saleId, variantId, _) = await SeedCashSale(db, tenant, user);

        var customer = new Customer
        {
            TenantId = tenant.TenantId,
            Name = "Collected Credit Customer",
            MobileNumber = "9" + Guid.NewGuid().ToString("N")[..9],
            IsActive = true,
        };
        db.Customers.Add(customer);

        var ledger = new CustomerLedger
        {
            TenantId = tenant.TenantId,
            CustomerId = customer.Id,
            AmountDelta = 40m,
            BalanceAfter = 40m,
            State = CustomerLedgerState.Posted,
            ReferenceType = "Sale",
            ReferenceId = saleId,
            PostedAt = DateTime.UtcNow,
            CreatedByUserId = user.UserId,
        };
        db.CustomerLedgers.Add(ledger);
        await db.SaveChangesAsync();

        var collection = new CustomerCollection
        {
            TenantId = tenant.TenantId,
            CustomerId = customer.Id,
            Amount = 40m,
            AppliedAmount = 40m,
            UnappliedAmount = 0m,
            CollectedAt = DateTime.UtcNow,
            CollectedByUserId = Guid.NewGuid(),
            IdempotencyKey = Guid.NewGuid(),
        };
        db.CustomerCollections.Add(collection);
        await db.SaveChangesAsync();

        db.CustomerCollectionAllocations.Add(new CustomerCollectionAllocation
        {
            TenantId = tenant.TenantId,
            CustomerCollectionId = collection.Id,
            CustomerLedgerId = ledger.Id,
            AppliedAmount = 40m,
            ReversedAt = null,
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var tokenId = await SeedVoidToken(
            db, tenant.TenantId, user.UserId, saleId, 100m, Reason);

        var result = await VoidHandler(db, tenant, user).Handle(
            new VoidSale_Command
            {
                SaleId = saleId,
                Reason = Reason,
                ApprovalTokenId = tokenId,
            },
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(SaleVoidRules.CreditCollected, result.Code);

        db.ChangeTracker.Clear();

        var sale = await db.Sales.AsNoTracking().FirstAsync(s => s.Id == saleId);
        Assert.Null(sale.VoidedAt);
        Assert.False(await db.SaleVoids.AnyAsync(v => v.SaleId == saleId));

        var stock = await db.InventoryStocks.AsNoTracking()
            .FirstAsync(s => s.ProductVariantId == variantId);
        Assert.Equal(9m, stock.QuantityOnHand);

        var token = await db.ApprovalTokens.AsNoTracking()
            .FirstAsync(t => t.Id == tokenId);
        Assert.Null(token.ConsumedAt);
    }
    [PostgreSqlC1Fact]
    public async Task Void_ReversesTheSalesCreditPortion_OnTheCustomerLedger()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        var user = new TestUserContext();
        var (saleId, _, _) = await SeedCashSale(db, tenant, user);
        // Credit-portion stand-in: the ledger debit a credit sale posts for this sale.
        var customer = new Customer
        {
            TenantId = tenant.TenantId, Name = "Void Credit Customer",
            MobileNumber = "9" + Guid.NewGuid().ToString("N")[..9], IsActive = true,
        };
        db.Customers.Add(customer);
        db.CustomerLedgers.Add(new CustomerLedger
        {
            TenantId = tenant.TenantId, CustomerId = customer.Id, AmountDelta = 40m, BalanceAfter = 40m,
            State = CustomerLedgerState.Posted, ReferenceType = "Sale", ReferenceId = saleId,
            PostedAt = DateTime.UtcNow, CreatedByUserId = user.UserId,
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var r = await VoidHandler(db, tenant, user).Handle(new VoidSale_Command
        {
            SaleId = saleId, Reason = Reason,
            ApprovalTokenId = await SeedVoidToken(db, tenant.TenantId, user.UserId, saleId, 100m, Reason),
        }, CancellationToken.None);

        Assert.True(r.IsSuccess, r.Error);
        Assert.Equal(40m, r.Data!.CreditReversed);
        var balance = await db.CustomerLedgers
            .Where(l => l.CustomerId == customer.Id && l.State == CustomerLedgerState.Posted)
            .SumAsync(l => l.AmountDelta);
        Assert.Equal(0m, balance);
        Assert.True(await db.CustomerLedgers.AnyAsync(l =>
            l.CustomerId == customer.Id && l.ReferenceType == "SaleVoid" && l.AmountDelta == -40m));
    }

    [PostgreSqlC1Fact]
    public async Task Void_StoreCreditSale_ReissuesRedeemedCredit()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        var user = new TestUserContext();

        var seeded = await SeedCashSale(db, tenant, user);

        var customer = new Customer
        {
            TenantId = tenant.TenantId,
            Name = "Void Store Credit Customer",
            MobileNumber = "9" + Guid.NewGuid().ToString("N")[..9],
            IsActive = true,
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var credit = new StoreCreditService(db);
        await credit.IssueAsync(
            tenant.TenantId, customer.Id, 100m,
            "TestSeed", Guid.NewGuid(), user.UserId);
        await db.SaveChangesAsync();

        Assert.Equal(100m, await credit.GetBalanceAsync(tenant.TenantId, customer.Id));

        var saleHandler = new CompleteSale_Handler(
            db, tenant, user,
            new InvoiceNumberGenerator(db, tenant),
            new AuditLogService(db, tenant, user, new HttpContextAccessor()),
            credit);

        var saleResult = await saleHandler.Handle(new CompleteSale_Command
        {
            CustomerId = customer.Id,
            Items = new()
            {
                new() { ProductVariantId = seeded.VariantId, Quantity = 1m }
            },
            Payments = new()
            {
                new() { PaymentMode = PaymentMode.StoreCredit, Amount = 100m }
            },
            AcknowledgedGrandTotal = 100m,
        }, CancellationToken.None);

        Assert.True(saleResult.IsSuccess, saleResult.Error);
        var saleId = saleResult.Data!.SaleId;

        db.ChangeTracker.Clear();
        Assert.Equal(0m, await credit.GetBalanceAsync(tenant.TenantId, customer.Id));

        var tokenId = await SeedVoidToken(
            db, tenant.TenantId, user.UserId, saleId, 100m, Reason);

        var voidResult = await VoidHandler(db, tenant, user).Handle(new VoidSale_Command
        {
            SaleId = saleId,
            Reason = Reason,
            ApprovalTokenId = tokenId,
        }, CancellationToken.None);

        Assert.True(voidResult.IsSuccess, voidResult.Error);
        Assert.Equal(100m, voidResult.Data!.StoreCreditReissued);

        db.ChangeTracker.Clear();

        var saleVoid = await db.SaleVoids.AsNoTracking()
            .SingleAsync(v => v.SaleId == saleId);

        Assert.Equal(100m, saleVoid.StoreCreditReissued);
        Assert.Equal(100m, await credit.GetBalanceAsync(tenant.TenantId, customer.Id));

        var reissue = await db.StoreCreditLedgers.AsNoTracking()
            .SingleAsync(l =>
                l.CustomerId == customer.Id &&
                l.ReferenceType == "SaleVoid" &&
                l.ReferenceId == saleVoid.Id);

        Assert.Equal(100m, reissue.AmountDelta);
    }
    [PostgreSqlC1Fact]
    public async Task VoidToken_IssuedByManagerPin_IsBound_AndUsable_ButNotAcrossShops()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        var user = new TestUserContext();
        var (saleId, _, _) = await SeedCashSale(db, tenant, user);
        var hasher = new PasswordHasher();
        var email = $"void-mgr-{Guid.NewGuid():N}@example.com";
        db.Users.Add(new User
        {
            TenantId = Guid.NewGuid(), Email = email, PasswordHash = "x", FullName = "Other Shop Mgr",
            Role = UserRole.StoreManager, IsActive = true, PinHash = hasher.Hash("2468"), PinSetAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var issuer = new RequestSaleVoidToken_Handler(db, tenant, user, hasher);
        var foreign = await issuer.Handle(new RequestSaleVoidToken_Command
        {
            SaleId = saleId, Reason = Reason, ManagerEmail = email, Pin = "2468",
        }, CancellationToken.None);
        Assert.False(foreign.IsSuccess);
        Assert.Equal("Manager not found.", foreign.Error);

        var localEmail = $"void-mgr-{Guid.NewGuid():N}@example.com";
        db.Users.Add(new User
        {
            TenantId = tenant.TenantId, Email = localEmail, PasswordHash = "x", FullName = "Shop Mgr",
            Role = UserRole.StoreManager, IsActive = true, PinHash = hasher.Hash("1357"), PinSetAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        var issued = await issuer.Handle(new RequestSaleVoidToken_Command
        {
            SaleId = saleId, Reason = Reason, ManagerEmail = localEmail, Pin = "1357",
        }, CancellationToken.None);
        Assert.True(issued.IsSuccess, issued.Error);
        Assert.Equal(100m, issued.Data!.GrandTotal);

        var voided = await VoidHandler(db, tenant, user).Handle(new VoidSale_Command
        {
            SaleId = saleId, Reason = Reason, ApprovalTokenId = issued.Data.ApprovalTokenId,
        }, CancellationToken.None);
        Assert.True(voided.IsSuccess, voided.Error);
    }

    /// Seeds a variant priced 100 with a 12% GST rate (tax-exclusive), opens the
    /// cashier's shift, and posts a cash sale of 1 unit - grand total 112.00
    /// (100 net + 12 GST). Mirrors SeedCashSale but with a real GST rate so the
    /// void math has tax in it to get wrong.
    private static async Task<(Guid SaleId, Guid VariantId, Guid ShiftId)> SeedGstCashSale(
        BoutiqueDbContext db, TenantContext tenant, TestUserContext user)
    {
        var tid = tenant.TenantId;
        var cat = new Category { TenantId = tid, Name = "VG-" + Guid.NewGuid().ToString("N")[..6], IsActive = true };
        db.Categories.Add(cat);
        var prod = new Product
        {
            TenantId = tid, Name = "Void GST Widget", ProductCode = "VG-" + Guid.NewGuid().ToString("N")[..6],
            CategoryId = cat.Id, GstRate = 12m, IsTaxInclusive = false, IsActive = true,
        };
        db.Products.Add(prod);
        var variant = new ProductVariant
        {
            TenantId = tid, ProductId = prod.Id, Sku = "VG-" + Guid.NewGuid().ToString("N")[..8],
            CostPrice = 60m, SellingPrice = 100m, IsActive = true,
        };
        db.ProductVariants.Add(variant);
        db.InventoryStocks.Add(new InventoryStock
        {
            TenantId = tid, ProductVariantId = variant.Id, QuantityOnHand = 10m,
            AverageCost = 60m, TotalCostValue = 600m, LastUpdatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var shiftId = await TestShifts.EnsureOpenAsync(db, tid, user.UserId, 100m);
        var handler = new CompleteSale_Handler(db, tenant, user, new InvoiceNumberGenerator(db, tenant),
            new AuditLogService(db, tenant, user, new HttpContextAccessor()), new StoreCreditService(db));
        var r = await handler.Handle(new CompleteSale_Command
        {
            Items = new() { new() { ProductVariantId = variant.Id, Quantity = 1 } },
            Payments = new() { new() { PaymentMode = PaymentMode.Cash, Amount = 112m, CashReceived = 112m, CashApplied = 112m, ChangeGiven = 0m } },
            AcknowledgedGrandTotal = 112m,
        }, CancellationToken.None);
        Assert.True(r.IsSuccess, r.Error);
        db.ChangeTracker.Clear();
        return (r.Data!.SaleId, variant.Id, shiftId);
    }

    // ------------------------------------------------------------------
    // C4 real backlog item 2 (P0-B): "Source inspection found no explicit
    // regression tests for voiding when active GST configuration is absent
    // or replaced." (C4_DEFECT_REGISTER.md / C4_REVIEW_AND_CLOSURE.md).
    // VoidSale_Handler never queries GstConfigurations at all - it only ever
    // reads the sale's own posted snapshot (GrandTotal, UnitCostSnapshot).
    // These two tests make that independence an explicit, named regression
    // rather than an unstated side effect of every other test happening to
    // run without a GstConfiguration row.
    // ------------------------------------------------------------------

    [PostgreSqlC1Fact]
    public async Task Void_WhenNoActiveGstConfigurationExists_StillReversesCorrectly()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        var user = new TestUserContext();

        Assert.False(await db.GstConfigurations.AnyAsync(g => g.TenantId == tenant.TenantId));

        var (saleId, variantId, shiftId) = await SeedGstCashSale(db, tenant, user);

        Assert.False(await db.GstConfigurations.AnyAsync(g => g.TenantId == tenant.TenantId),
            "Posting a GST-rated sale must not itself create a GstConfiguration row.");

        var tokenId = await SeedVoidToken(db, tenant.TenantId, user.UserId, saleId, 112m, Reason);
        var r = await VoidHandler(db, tenant, user).Handle(
            new VoidSale_Command { SaleId = saleId, Reason = Reason, ApprovalTokenId = tokenId }, CancellationToken.None);

        Assert.True(r.IsSuccess, r.Error);
        Assert.Equal(112m, r.Data!.GrandTotal);
        Assert.Equal(112m, r.Data!.CashReturned);
        db.ChangeTracker.Clear();

        var sale = await db.Sales.AsNoTracking().FirstAsync(s => s.Id == saleId);
        Assert.NotNull(sale.VoidedAt);
        var stock = await db.InventoryStocks.AsNoTracking().FirstAsync(s => s.ProductVariantId == variantId);
        Assert.Equal(10m, stock.QuantityOnHand);
        Assert.Equal(60m, stock.AverageCost);
        Assert.True(await db.InventoryLedger.AnyAsync(l => l.ProductVariantId == variantId
            && l.MovementType == MovementType.SaleVoid && l.QuantityChange == 1m && l.UnitCost == 60m));

        var recon = new DailyReconciliationService(db, tenant);
        var businessDate = (await db.Shifts.AsNoTracking().FirstAsync(s => s.Id == shiftId)).BusinessDate;
        var report = await recon.GetDailyReconciliationAsync(businessDate, tenant.TenantId, CancellationToken.None);
        Assert.Equal(1m, report.VoidedSalesCount);
        Assert.Equal(112m, report.VoidedSalesGross);
        Assert.Equal(100m, report.ExpectedCash); // shift's opening float only - sale's cash nets to zero

        Assert.False(await db.GstConfigurations.AnyAsync(g => g.TenantId == tenant.TenantId),
            "Voiding must not create, require, or depend on a GstConfiguration row.");
    }

    [PostgreSqlC1Fact]
    public async Task Void_AfterActiveGstConfigurationReplaced_UsesSaleSnapshot_NotNewConfig()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        var user = new TestUserContext();
        var tid = tenant.TenantId;

        // Active GST configuration at the time of sale.
        var original = new GstConfiguration
        {
            TenantId = tid, GstRegistrationNumber = "OLDGSTIN1234", LegalBusinessName = "Old Co",
            IsInterStateEnabled = false, DefaultGstType = GstType.Intrastate, IsActive = true,
            CreatedByUserId = user.UserId,
        };
        db.GstConfigurations.Add(original);
        await db.SaveChangesAsync();

        var (saleId, variantId, shiftId) = await SeedGstCashSale(db, tenant, user);

        // The configuration is replaced AFTER the sale posts but BEFORE the void -
        // e.g. the shop's GSTIN changed, or it switched intrastate/interstate
        // registration. The sale's own GrandTotal/UnitCostSnapshot already baked
        // in the OLD rate; nothing about voiding should look at the new one.
        // Re-fetch "original" first: SeedGstCashSale ends with ChangeTracker.Clear(),
        // which detached it, so mutating the stale in-memory reference directly
        // would never reach the database.
        original = await db.GstConfigurations.SingleAsync(g => g.TenantId == tid && g.GstRegistrationNumber == "OLDGSTIN1234");
        original.IsActive = false;
        var replacement = new GstConfiguration
        {
            TenantId = tid, GstRegistrationNumber = "NEWGSTIN5678", LegalBusinessName = "New Co",
            IsInterStateEnabled = true, DefaultGstType = GstType.Interstate, IsActive = true,
            CreatedByUserId = user.UserId,
        };
        db.GstConfigurations.Add(replacement);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var tokenId = await SeedVoidToken(db, tenant.TenantId, user.UserId, saleId, 112m, Reason);
        var r = await VoidHandler(db, tenant, user).Handle(
            new VoidSale_Command { SaleId = saleId, Reason = Reason, ApprovalTokenId = tokenId }, CancellationToken.None);

        // Same result as the no-config case above, byte-for-byte: the replaced
        // configuration (different GSTIN, different inter/intrastate type) changed
        // nothing about what comes back out of the void.
        Assert.True(r.IsSuccess, r.Error);
        Assert.Equal(112m, r.Data!.GrandTotal);
        Assert.Equal(112m, r.Data!.CashReturned);
        db.ChangeTracker.Clear();

        var sale = await db.Sales.AsNoTracking().FirstAsync(s => s.Id == saleId);
        Assert.NotNull(sale.VoidedAt);
        var stock = await db.InventoryStocks.AsNoTracking().FirstAsync(s => s.ProductVariantId == variantId);
        Assert.Equal(10m, stock.QuantityOnHand);
        Assert.Equal(60m, stock.AverageCost);
        Assert.True(await db.InventoryLedger.AnyAsync(l => l.ProductVariantId == variantId
            && l.MovementType == MovementType.SaleVoid && l.QuantityChange == 1m && l.UnitCost == 60m));

        // The configuration swap itself is untouched by the void - proves
        // VoidSale_Handler never reads, let alone writes, GstConfigurations.
        var configs = await db.GstConfigurations.AsNoTracking()
            .Where(g => g.TenantId == tid).OrderBy(g => g.GstRegistrationNumber).ToListAsync();
        Assert.Equal(2, configs.Count);
        Assert.False(configs.Single(c => c.GstRegistrationNumber == "OLDGSTIN1234").IsActive);
        Assert.True(configs.Single(c => c.GstRegistrationNumber == "NEWGSTIN5678").IsActive);
    }
}
