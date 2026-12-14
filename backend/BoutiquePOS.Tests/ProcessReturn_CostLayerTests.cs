// C4 Phase B - ProcessReturn_Handler refund reservation tests.
// Verifies (ADR 002):
//   Test 1  - happy path creates a Pending RefundReservation, increments stock,
//             writes the ledger row, and leaves SaleReturn at Pending.
//   Test 2  - two concurrent ProcessReturn_Handler calls for the same SaleItem
//             serialize on SELECT ... FOR UPDATE; exactly one succeeds, the
//             loser fails eligibility. This is the PRIMARY double-refund fix.
//   Test 2b - the partial unique index blocks two active (Pending/Unknown)
//             RefundReservation rows for the same SaleReturnItemId. This is the
//             SECONDARY defense - it does not close the top-level race.
//
// Test 1 uses the outer-transaction rollback pattern (single connection, no
// concurrency, leaves no residue). Tests 2 and 2b use the write-and-assert
// pattern because they need real committed rows on separate connections -
// Dcore2ConcurrencyTests.cs establishes this pattern for this suite.

using BoutiquePOS.Application.Features.Returns.ProcessReturn;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class ProcessReturn_CostLayerTests
{
    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "BoutiqueOwner";
    }

    private static (string Cs, string Suffix) GetConfig()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        var b = new NpgsqlConnectionStringBuilder(cs);
        Assert.True(
            string.Equals("boutiquepos_c1", b.Database, StringComparison.OrdinalIgnoreCase),
            "Integration tests must use boutiquepos_c1.");
        return (cs!, Guid.NewGuid().ToString("N")[..8]);
    }

    private static TenantContext NewTenant(Guid tid, string suffix)
    {
        var t = new TenantContext();
        t.SetTenant(tid, "c4-refund-reservation-" + suffix);
        return t;
    }

    private static BoutiqueDbContext NewDb(string cs, Guid tid, string suffix)
        => new BoutiqueDbContext(
            new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options,
            NewTenant(tid, suffix));

    private static DbContextOptions<BoutiqueDbContext> NewOptions(string cs)
        => new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;

    // Seeds a Category, Product, ProductVariant, InventoryStock, Sale, and one
    // SaleItem, saves them, and returns the ids. CashierUserId is a synthetic
    // Guid - ProcessReturn only needs it to exist, it is not validated.
    private static async Task<(Guid VariantId, Guid SaleId, Guid SaleItemId)>
        SeedSaleWithOneItem(
            BoutiqueDbContext db,
            Guid tid,
            string suffix,
            decimal quantity = 3m,
            decimal unitPrice = 100m,
            decimal? unitCostSnapshot = 60m,
            decimal gstRate = 18m,
            decimal initialStockQty = 0m)
    {
        var category = new Domain.Entities.Catalog.Category
        {
            TenantId = tid,
            Name = "C4RefCat-" + suffix
        };
        var product = new Domain.Entities.Catalog.Product
        {
            TenantId = tid,
            Name = "C4RefProd-" + suffix,
            ProductCode = "C4REF-" + suffix,
            CategoryId = category.Id,
            GstRate = gstRate,
            IsActive = true
        };
        var variant = new Domain.Entities.Catalog.ProductVariant
        {
            TenantId = tid,
            ProductId = product.Id,
            Sku = "C4REF-SKU-" + suffix,
            SellingPrice = unitPrice,
            IsActive = true
        };

        var sale = new Sale
        {
            TenantId = tid,
            CashierUserId = Guid.NewGuid(),
            SubTotal = quantity * unitPrice,
            ItemDiscountTotal = 0m,
            InvoiceDiscountAmount = 0m,
            TaxableTotal = quantity * unitPrice,
            GstTotal = 0m,
            GrandTotal = quantity * unitPrice
        };

        var saleItem = new SaleItem
        {
            TenantId = tid,
            SaleId = sale.Id,
            ProductVariantId = variant.Id,
            Quantity = quantity,
            UnitPrice = unitPrice,
            LineTotal = quantity * unitPrice,
            UnitCostSnapshot = unitCostSnapshot,
            GstRate = gstRate,
            GstAmount = 0m,
            TaxableAmount = quantity * unitPrice,
            TaxInclusiveSnapshot = false
        };

        var stock = new InventoryStock
        {
            TenantId = tid,
            ProductVariantId = variant.Id,
            QuantityOnHand = initialStockQty,
            LastUpdatedAt = DateTime.UtcNow
        };

        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.Sales.Add(sale);
        db.SaleItems.Add(saleItem);
        db.InventoryStocks.Add(stock);
        await db.SaveChangesAsync();

        return (variant.Id, sale.Id, saleItem.Id);
    }

    private static ProcessReturn_Handler BuildHandler(BoutiqueDbContext db, Guid tid, string suffix)
        => new ProcessReturn_Handler(db, NewTenant(tid, suffix), new TestUserContext());

    // -------------------------------------------------------------------
    // Test 1 - happy path.
    // -------------------------------------------------------------------
    [PostgreSqlC1Fact]
    public async Task Return_CreatesPendingReservation_AndIncrementsStock()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var (variantId, saleId, saleItemId) =
            await SeedSaleWithOneItem(db, tid, suffix,
                quantity: 3m, unitPrice: 100m, unitCostSnapshot: 60m,
                initialStockQty: 5m);

        var handler = BuildHandler(db, tid, suffix);
        var cmd = new ProcessReturn_Command
        {
            OriginalSaleId = saleId,
            ReturnReason = "C4 refund test " + suffix,
            Items = new List<ReturnItemInput>
            {
                new() { SaleItemId = saleItemId, ReturnQuantity = 2m }
            }
        };

        var result = await handler.Handle(cmd, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);

        db.ChangeTracker.Clear();

        // SaleReturn header exists and is Pending.
        var saleReturn = await db.SaleReturns
            .IgnoreQueryFilters()
            .SingleAsync(r => r.TenantId == tid);
        Assert.Equal(ReturnStatus.Pending, saleReturn.Status);
        Assert.Equal(200m, saleReturn.TotalRefundableAmount);   // 2 * 100

        // One SaleReturnItem and exactly one Pending RefundReservation.
        var returnItem = await db.SaleReturnItems
            .IgnoreQueryFilters()
            .SingleAsync(ri => ri.TenantId == tid);
        Assert.Equal(2m, returnItem.ReturnQuantity);

        var reservation = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(rr => rr.SaleReturnItemId == returnItem.Id);
        Assert.Equal(RefundReservationState.Pending, reservation.State);
        Assert.Equal(2m, reservation.ReservedQuantity);
        Assert.Equal(200m, reservation.ReservedAmount);
        Assert.Null(reservation.ResolvedAt);            // Pending is unresolved
        Assert.Null(reservation.ResolvedByUserId);

        // Stock incremented at Pending (ADR 002 sec 7).
        var stock = await db.InventoryStocks
            .IgnoreQueryFilters()
            .SingleAsync(s => s.TenantId == tid && s.ProductVariantId == variantId);
        Assert.Equal(7m, stock.QuantityOnHand);         // 5 + 2

        // InventoryLedger row recorded with SaleReturn movement.
        var ledger = await db.InventoryLedger
            .IgnoreQueryFilters()
            .SingleAsync(l => l.TenantId == tid
                           && l.ProductVariantId == variantId
                           && l.MovementType == MovementType.SaleReturn);
        Assert.Equal(2m, ledger.QuantityChange);

        await tx.RollbackAsync();
    }

    // -------------------------------------------------------------------
    // Test 2 - PRIMARY race defense: two concurrent returns on the same
    // SaleItem must serialize on SELECT ... FOR UPDATE. Exactly one succeeds.
    // -------------------------------------------------------------------
    [PostgreSqlC1Fact]
    public async Task Concurrent_Returns_OnSameSaleItem_Serialize_AndSecondFails()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        var options = NewOptions(cs);

        // Seed and COMMIT (no outer transaction - each concurrent call needs its
        // own transaction to exercise the row lock).
        Guid saleId, saleItemId;
        await using (var seedDb = new BoutiqueDbContext(options, NewTenant(tid, suffix)))
        {
            var seeded = await SeedSaleWithOneItem(seedDb, tid, suffix,
                quantity: 3m, unitPrice: 100m, unitCostSnapshot: 60m,
                initialStockQty: 5m);
            saleId = seeded.SaleId;
            saleItemId = seeded.SaleItemId;
        }

        // Barrier ensures both handler tasks reach the FOR UPDATE before either
        // can observe the other's commit. Without it this test could pass
        // trivially on a machine where the two tasks serialize by accident.
        using var barrier = new Barrier(2);

        var cmd = new ProcessReturn_Command
        {
            OriginalSaleId = saleId,
            ReturnReason = "C4 concurrent refund " + suffix,
            Items = new List<ReturnItemInput>
            {
                new() { SaleItemId = saleItemId, ReturnQuantity = 2m }
            }
        };

        async Task<BoutiquePOS.Application.Common.Result<ProcessReturn_Response>> Run()
        {
            await using var db = new BoutiqueDbContext(options, NewTenant(tid, suffix));
            var handler = new ProcessReturn_Handler(db, NewTenant(tid, suffix), new TestUserContext());
            barrier.SignalAndWait(TimeSpan.FromSeconds(10));
            return await handler.Handle(cmd, CancellationToken.None);
        }

        var results = await Task.WhenAll(Run(), Run());

        var successes = results.Count(r => r.IsSuccess);
        var failures  = results.Where(r => !r.IsSuccess).ToList();

        Assert.Equal(1, successes);
        Assert.Single(failures);
        Assert.Contains("Maximum returnable quantity", failures[0].Error ?? "");

        // Exactly one SaleReturnItem and one RefundReservation landed.
        await using var verifyDb = new BoutiqueDbContext(options, NewTenant(tid, suffix));
        var returnItemCount = await verifyDb.SaleReturnItems
            .IgnoreQueryFilters()
            .CountAsync(ri => ri.TenantId == tid);
        Assert.Equal(1, returnItemCount);

        var reservationCount = await verifyDb.RefundReservations
            .IgnoreQueryFilters()
            .CountAsync(rr => rr.TenantId == tid);
        Assert.Equal(1, reservationCount);

        // Cleanup: this test uses real committed rows, not rollback.
        var cleanupReturns = await verifyDb.SaleReturns
            .IgnoreQueryFilters().Where(r => r.TenantId == tid).ToListAsync();
        var cleanupReturnItems = await verifyDb.SaleReturnItems
            .IgnoreQueryFilters().Where(ri => ri.TenantId == tid).ToListAsync();
        var cleanupReservations = await verifyDb.RefundReservations
            .IgnoreQueryFilters().Where(rr => rr.TenantId == tid).ToListAsync();
        var cleanupLedger = await verifyDb.InventoryLedger
            .IgnoreQueryFilters().Where(l => l.TenantId == tid).ToListAsync();
        var cleanupReturnLedger = await verifyDb.ReturnLedger
            .IgnoreQueryFilters().Where(rl => rl.TenantId == tid).ToListAsync();
        verifyDb.RefundReservations.RemoveRange(cleanupReservations);
        verifyDb.ReturnLedger.RemoveRange(cleanupReturnLedger);
        verifyDb.InventoryLedger.RemoveRange(cleanupLedger);
        verifyDb.SaleReturnItems.RemoveRange(cleanupReturnItems);
        verifyDb.SaleReturns.RemoveRange(cleanupReturns);
        await verifyDb.SaveChangesAsync();
    }

    // -------------------------------------------------------------------
    // Test 2b - SECONDARY defense: partial unique index blocks two active
    // reservations for the same SaleReturnItemId. Single-threaded.
    // -------------------------------------------------------------------
    [PostgreSqlC1Fact]
    public async Task TwoPendingReservations_ForSameSaleReturnItem_ViolatePartialUniqueIndex()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);

        // Seed a sale and manually create one SaleReturnItem (no handler call -
        // this test is purely about the DB constraint).
        var (_, saleId, saleItemId) = await SeedSaleWithOneItem(db, tid, suffix);

        var saleReturn = new SaleReturn
        {
            TenantId = tid,
            OriginalSaleId = saleId,
            ReturnReason = "C4 partial-index test " + suffix,
            Status = ReturnStatus.Pending,
            TotalRefundableAmount = 100m,
            ProcessedByUserId = Guid.NewGuid()
        };
        var returnItem = new SaleReturnItem
        {
            TenantId = tid,
            SaleReturnId = saleReturn.Id,
            OriginalSaleItemId = saleItemId,
            ProductVariantId = Guid.NewGuid(),
            ReturnQuantity = 1m,
            UnitPrice = 100m,
            LineTotal = 100m
        };
        db.SaleReturns.Add(saleReturn);
        db.SaleReturnItems.Add(returnItem);

        var first = new RefundReservation
        {
            TenantId = tid,
            SaleReturnItemId = returnItem.Id,
            ReservedQuantity = 1m,
            ReservedAmount = 100m,
            State = RefundReservationState.Pending,
            ReservedAt = DateTime.UtcNow
        };
        db.RefundReservations.Add(first);
        await db.SaveChangesAsync();

        // Second active reservation for the same SaleReturnItemId must fail.
        var second = new RefundReservation
        {
            TenantId = tid,
            SaleReturnItemId = returnItem.Id,
            ReservedQuantity = 1m,
            ReservedAmount = 100m,
            State = RefundReservationState.Pending,
            ReservedAt = DateTime.UtcNow
        };
        db.RefundReservations.Add(second);

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var pgEx = ex.InnerException as Npgsql.PostgresException;
        Assert.NotNull(pgEx);
        Assert.Equal("23505", pgEx!.SqlState);              // unique_violation
        Assert.Contains("IX_RefundReservations_SaleReturnItemId", pgEx.ConstraintName ?? "");

        // Cleanup: committed rows.
        db.ChangeTracker.Clear();
        var toDelete = await db.RefundReservations
            .IgnoreQueryFilters().Where(rr => rr.TenantId == tid).ToListAsync();
        db.RefundReservations.RemoveRange(toDelete);
        var retItems = await db.SaleReturnItems
            .IgnoreQueryFilters().Where(ri => ri.TenantId == tid).ToListAsync();
        db.SaleReturnItems.RemoveRange(retItems);
        var rets = await db.SaleReturns
            .IgnoreQueryFilters().Where(r => r.TenantId == tid).ToListAsync();
        db.SaleReturns.RemoveRange(rets);
        await db.SaveChangesAsync();
    }
}