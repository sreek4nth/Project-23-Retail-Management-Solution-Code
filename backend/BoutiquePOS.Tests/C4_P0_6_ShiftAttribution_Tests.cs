// C4 P0-6 regression tests: shift/store attribution of cash.
// Policy (owner decision 18 Nov 2026, "require open shift"): cash postings require
// the acting user's open shift and persist ShiftId; expected cash is computed by
// ShiftId; one store per shop; cashiers open their own shift.

using BoutiquePOS.Application.Common.Shifts;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Collections.RecordCollection;
using BoutiquePOS.Application.Features.Reconciliation.Daily;
using BoutiquePOS.Application.Features.Shifts.Close;
using BoutiquePOS.Application.Features.Shifts.Reopen;
using BoutiquePOS.Application.Features.SupplierPayments;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using BoutiquePOS.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class C4_P0_6_ShiftAttribution_Tests
{
    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "Cashier";
    }

    private sealed class TestInvoiceGen : IInvoiceNumberGenerator
    {
        private int _n;
        public Task<string> GenerateNextInvoiceNumberAsync(CancellationToken ct = default)
            => Task.FromResult("P06-" + (++_n).ToString("D6"));
    }

    private sealed class NoopAudit : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description,
            Guid? entityId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description,
            Guid? entityId = null) { }
    }

    private static string GetConnectionString()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        Assert.True(string.Equals("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database,
            StringComparison.OrdinalIgnoreCase), "Integration tests must use boutiquepos_c1.");
        return cs!;
    }

    private static (BoutiqueDbContext Db, TenantContext Tenant) NewDb()
    {
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "c4-p06-" + tid.ToString("N")[..8]);
        var db = new BoutiqueDbContext(
            new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(GetConnectionString()).Options, tenant);
        return (db, tenant);
    }

    private static async Task<Guid> SeedVariant(BoutiqueDbContext db, Guid tid, decimal price)
    {
        var cat = new Category { TenantId = tid, Name = "P06-" + Guid.NewGuid().ToString("N")[..6], IsActive = true };
        db.Categories.Add(cat);
        var prod = new Product
        {
            TenantId = tid, Name = "Shift Widget", ProductCode = "P06-" + Guid.NewGuid().ToString("N")[..6],
            CategoryId = cat.Id, GstRate = 0m, IsTaxInclusive = false, IsActive = true,
        };
        db.Products.Add(prod);
        var variant = new ProductVariant
        {
            TenantId = tid, ProductId = prod.Id, Sku = "P06-" + Guid.NewGuid().ToString("N")[..8],
            CostPrice = price / 2, SellingPrice = price, IsActive = true,
        };
        db.ProductVariants.Add(variant);
        db.InventoryStocks.Add(new InventoryStock
        {
            TenantId = tid, ProductVariantId = variant.Id, QuantityOnHand = 50m, LastUpdatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        return variant.Id;
    }

    private static CompleteSale_Handler SaleHandler(BoutiqueDbContext db, TenantContext tenant, TestUserContext user)
        => new(db, tenant, user, new TestInvoiceGen(),
               new AuditLogService(db, tenant, user, new Microsoft.AspNetCore.Http.HttpContextAccessor()),
               new StoreCreditService(db));

    private static CompleteSale_Command CashSale(Guid variantId, decimal amount) => new()
    {
        Items = new List<CompleteSaleLineInput> { new() { ProductVariantId = variantId, Quantity = 1 } },
        Payments = new List<CompleteSalePaymentInput>
        {
            new() { PaymentMode = PaymentMode.Cash, Amount = amount, CashReceived = amount, CashApplied = amount, ChangeGiven = 0m },
        },
        AcknowledgedGrandTotal = amount,
    };

    private static CompleteSale_Command UpiSale(Guid variantId, decimal amount) => new()
    {
        Items = new List<CompleteSaleLineInput> { new() { ProductVariantId = variantId, Quantity = 1 } },
        Payments = new List<CompleteSalePaymentInput>
        {
            new() { PaymentMode = PaymentMode.UPI, Amount = amount, ReferenceNumber = "UPI-P06", Operator = "c1" },
        },
        AcknowledgedGrandTotal = amount,
    };

    [PostgreSqlC1Fact]
    public async Task CashSale_WithoutOpenShift_IsRefused_AndNothingPosted()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        var variantId = await SeedVariant(db, tenant.TenantId, 100m);
        var user = new TestUserContext();

        var r = await SaleHandler(db, tenant, user).Handle(CashSale(variantId, 100m), CancellationToken.None);

        Assert.False(r.IsSuccess);
        Assert.Equal(ShiftGuard.NoOpenShiftCode, r.Code);
        Assert.False(await db.Sales.AnyAsync(s => s.TenantId == tenant.TenantId));
        var stock = await db.InventoryStocks.AsNoTracking().FirstAsync(s => s.ProductVariantId == variantId);
        Assert.Equal(50m, stock.QuantityOnHand);
    }

    [PostgreSqlC1Fact]
    public async Task NonCashSale_WithoutOpenShift_Posts_WithNullShiftId()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        var variantId = await SeedVariant(db, tenant.TenantId, 100m);
        var user = new TestUserContext();

        var r = await SaleHandler(db, tenant, user).Handle(UpiSale(variantId, 100m), CancellationToken.None);

        Assert.True(r.IsSuccess, r.Error);
        var sale = await db.Sales.AsNoTracking().FirstAsync(s => s.Id == r.Data!.SaleId);
        Assert.Null(sale.ShiftId);
    }

    [PostgreSqlC1Fact]
    public async Task CashSale_WithOpenShift_StampsShiftId()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        var variantId = await SeedVariant(db, tenant.TenantId, 100m);
        var user = new TestUserContext();
        var shiftId = await TestShifts.EnsureOpenAsync(db, tenant.TenantId, user.UserId, 100m);

        var r = await SaleHandler(db, tenant, user).Handle(CashSale(variantId, 100m), CancellationToken.None);

        Assert.True(r.IsSuccess, r.Error);
        var sale = await db.Sales.AsNoTracking().FirstAsync(s => s.Id == r.Data!.SaleId);
        Assert.Equal(shiftId, sale.ShiftId);
    }

    // The defect the review found: the pre-P0-6 inference attributed every cash sale
    // of the same cashier on the same business date to whichever shift was closing,
    // so a second shift on the same day re-counted the first shift's cash.
    [PostgreSqlC1Fact]
    public async Task SecondShiftSameDay_ExpectedCash_ExcludesFirstShiftsCash()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        var variantId = await SeedVariant(db, tenant.TenantId, 100m);
        var user = new TestUserContext();
        var service = new DailyReconciliationService(db, tenant);

        var shift1 = await TestShifts.EnsureOpenAsync(db, tenant.TenantId, user.UserId, 100m);
        var sale = await SaleHandler(db, tenant, user).Handle(CashSale(variantId, 100m), CancellationToken.None);
        Assert.True(sale.IsSuccess, sale.Error);
        Assert.Equal(200m, await service.ComputeExpectedCashAsync(shift1, CancellationToken.None));

        var close = await new CloseShift_Handler(db, tenant, user, new NoopAudit(), service)
            .Handle(new CloseShift_Command { ShiftId = shift1, CountedCash = 200m }, CancellationToken.None);
        Assert.True(close.IsSuccess, close.Error);

        var shift2 = await TestShifts.EnsureOpenAsync(db, tenant.TenantId, user.UserId, 50m);
        Assert.NotEqual(shift1, shift2);
        Assert.Equal(50m, await service.ComputeExpectedCashAsync(shift2, CancellationToken.None));

        // Daily view for the shifts' business date: both floats, the one sale once.
        var businessDate = (await db.Shifts.AsNoTracking().FirstAsync(s => s.Id == shift1)).BusinessDate;
        var report = await service.GetDailyReconciliationAsync(businessDate, tenant.TenantId, CancellationToken.None);
        Assert.Equal(150m, report.OpeningFloat);
        Assert.Equal(100m, report.CashSales);
        Assert.Equal(250m, report.ExpectedCash);
    }

    [PostgreSqlC1Fact]
    public async Task CashSale_AfterShiftClosed_IsRefused()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        var variantId = await SeedVariant(db, tenant.TenantId, 100m);
        var user = new TestUserContext();
        var service = new DailyReconciliationService(db, tenant);

        var shiftId = await TestShifts.EnsureOpenAsync(db, tenant.TenantId, user.UserId, 0m);
        var close = await new CloseShift_Handler(db, tenant, user, new NoopAudit(), service)
            .Handle(new CloseShift_Command { ShiftId = shiftId, CountedCash = 0m }, CancellationToken.None);
        Assert.True(close.IsSuccess, close.Error);

        var r = await SaleHandler(db, tenant, user).Handle(CashSale(variantId, 100m), CancellationToken.None);
        Assert.False(r.IsSuccess);
        Assert.Equal(ShiftGuard.NoOpenShiftCode, r.Code);
    }

    [PostgreSqlC1Fact]
    public async Task CashCollection_RequiresOpenShift_AndStampsIt()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        var customer = new Customer
        {
            TenantId = tenant.TenantId, Name = "P06 Customer",
            MobileNumber = "9" + Guid.NewGuid().ToString("N")[..9], IsActive = true,
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        var user = new TestUserContext();
        var handler = new RecordCollection_Handler(db, tenant, user, new NoopAudit());

        var refused = await handler.Handle(new RecordCollection_Command
        {
            CustomerId = customer.Id, Amount = 40m, PaymentMode = PaymentMode.Cash, IdempotencyKey = Guid.NewGuid(),
        }, CancellationToken.None);
        Assert.False(refused.IsSuccess);
        Assert.Equal(ShiftGuard.NoOpenShiftCode, refused.Code);
        db.ChangeTracker.Clear();

        var shiftId = await TestShifts.EnsureOpenAsync(db, tenant.TenantId, user.UserId);
        var ok = await handler.Handle(new RecordCollection_Command
        {
            CustomerId = customer.Id, Amount = 40m, PaymentMode = PaymentMode.Cash, IdempotencyKey = Guid.NewGuid(),
        }, CancellationToken.None);
        Assert.True(ok.IsSuccess, ok.Error);
        var row = await db.CustomerCollections.AsNoTracking().FirstAsync(c => c.Id == ok.Data!.CollectionId);
        Assert.Equal(shiftId, row.ShiftId);
    }

    [PostgreSqlC1Fact]
    public async Task CashSupplierPayment_RequiresOpenShift_AndStampsIt()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        var supplier = new Supplier
        {
            TenantId = tenant.TenantId, SupplierCode = "P06-" + Guid.NewGuid().ToString("N")[..8],
            Name = "P06 Supplier", IsActive = true, SupplierType = SupplierType.General, CreatedAt = DateTime.UtcNow,
        };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();
        await W4_TestPayables.PostedBillAsync(db, tenant.TenantId, supplier.Id, 100m, Guid.NewGuid());   // W4 slice 3 (G-19): something is owed
        var user = new TestUserContext { Role = "StoreManager" };
        var handler = new RecordSupplierPayment_Handler(db, tenant, user);
        var cmd = new RecordSupplierPayment_Command
        {
            SupplierId = supplier.Id, PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Amount = 25m, PaymentMode = PaymentMode.Cash,
        };

        var refused = await handler.Handle(cmd, CancellationToken.None);
        Assert.False(refused.IsSuccess);
        Assert.Equal(ShiftGuard.NoOpenShiftCode, refused.Code);
        db.ChangeTracker.Clear();

        var shiftId = await TestShifts.EnsureOpenAsync(db, tenant.TenantId, user.UserId);
        var ok = await handler.Handle(cmd, CancellationToken.None);
        Assert.True(ok.IsSuccess, ok.Error);
        var row = await db.SupplierPayments.AsNoTracking()
            .FirstAsync(p => p.TenantId == tenant.TenantId && p.SupplierId == supplier.Id);
        Assert.Equal(shiftId, row.ShiftId);
    }

    [PostgreSqlC1Fact]
    public async Task ReopenShift_WhileCashierHasAnotherOpenShift_IsRefused()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        var user = new TestUserContext();
        var service = new DailyReconciliationService(db, tenant);

        var first = await TestShifts.EnsureOpenAsync(db, tenant.TenantId, user.UserId);
        var close = await new CloseShift_Handler(db, tenant, user, new NoopAudit(), service)
            .Handle(new CloseShift_Command { ShiftId = first, CountedCash = 0m }, CancellationToken.None);
        Assert.True(close.IsSuccess, close.Error);
        await TestShifts.EnsureOpenAsync(db, tenant.TenantId, user.UserId);

        var reopen = await new ReopenShift_Handler(db, tenant, user, new NoopAudit())
            .Handle(new ReopenShift_Command { ShiftId = first, Reason = "recount", ReopenApprovalTokenId = Guid.NewGuid() },
                    CancellationToken.None);

        Assert.False(reopen.IsSuccess);
        Assert.Equal("shift_already_open", reopen.Code);
    }
}
