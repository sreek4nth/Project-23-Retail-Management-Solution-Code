// C4 ADR 001 - GoodsReceipt_Create_Handler cost layer + weighted-average tests.
// Verifies: cost layer created with real cost, AverageCost updated, ledger
// records cost. Uses a real Postgres transaction that rolls back at end.

using BoutiquePOS.Application.Features.GoodsReceipts.Create;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class GoodsReceipt_CostLayerTests
{
    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "BoutiqueOwner";
    }

    private sealed class NoopAuditLog : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description,
                             Guid? entityId = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public void LogInTransaction(AuditAction action, string entityType,
                                     string description, Guid? entityId = null) { }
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
        t.SetTenant(tid, "c4-cost-layer-" + suffix);
        return t;
    }

    private static BoutiqueDbContext NewDb(string cs, Guid tid, string suffix)
    {
        return new BoutiqueDbContext(
            new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options,
            NewTenant(tid, suffix));
    }

    private static async Task<(Category Cat, Product Product, ProductVariant Variant,
                               Supplier Supplier, PurchaseOrder Po, PurchaseOrderLineItem PoLine)>
        SeedApprovedPo(BoutiqueDbContext db, Guid tid, string suffix,
                       decimal orderedQty, decimal expectedCost)
    {
        var supplier = new Supplier
        {
            TenantId = tid,
            SupplierCode = "SUP-C4-" + suffix,
            Name = "C4Supplier-" + suffix,
            CreatedByUserId = Guid.NewGuid()
        };
        db.Suppliers.Add(supplier);

        var cat = new Category { TenantId = tid, Name = "C4CostCat-" + suffix };
        var prod = new Product
        {
            TenantId = tid,
            Name = "C4CostProd-" + suffix,
            ProductCode = "C4C-" + suffix,
            HsnCode = "6109",
            CategoryId = cat.Id
        };
        var variant = new ProductVariant
        {
            TenantId = tid,
            ProductId = prod.Id,
            Sku = "C4SKU-" + suffix,
            CostPrice = 0m,
            SellingPrice = 100m
        };
        var po = new PurchaseOrder
        {
            TenantId = tid,
            PoNumber = "PO-C4-" + suffix,
            Status = PurchaseOrderStatus.Approved,
            SupplierId = supplier.Id,
            CreatedByUserId = Guid.NewGuid(),
        };
        var poLine = new PurchaseOrderLineItem
        {
            TenantId = tid,
            PurchaseOrderId = po.Id,
            ProductVariantId = variant.Id,
            OrderedQuantity = orderedQty,
            ExpectedCostPrice = expectedCost,
            LineTotal = orderedQty * expectedCost,
        };
        po.LineItems.Add(poLine);

        db.Categories.Add(cat);
        db.Products.Add(prod);
        db.ProductVariants.Add(variant);
        db.PurchaseOrders.Add(po);
        await db.SaveChangesAsync();

        return (cat, prod, variant, supplier, po, poLine);
    }

    [PostgreSqlC1Fact]
    public async Task Receive_FirstTime_CreatesCostLayerAndSetsAverage()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var (_, _, variant, _, po, poLine) =
            await SeedApprovedPo(db, tid, suffix, orderedQty: 10m, expectedCost: 60m);

        var handler = new GoodsReceipt_Create_Handler(
            db,
            NewTenant(tid, suffix),
            new TestUserContext(),
            new NoopAuditLog());

        var cmd = new GoodsReceipt_Create_Command
        {
            OperationKey = "gr-" + Guid.NewGuid().ToString("N"),
            PurchaseOrderId = po.Id,
            ReceivedDate = DateOnly.FromDateTime(DateTime.UtcNow),
            LineItems =
            {
                new GoodsReceipt_LineItem_Dto
                {
                    PurchaseOrderLineItemId = poLine.Id,
                    ReceivedQuantity = 10,
                    ActualCostPrice = 60m,
                }
            }
        };

        var result = await handler.Handle(cmd, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);

        // Assert: one cost layer, real cost, not estimated
        var layer = await db.StockCostLayers
            .IgnoreQueryFilters()
            .SingleAsync(l => l.ProductVariantId == variant.Id);
        Assert.Equal(60m, layer.UnitCost);
        Assert.Equal(10m, layer.RemainingQuantity);
        Assert.False(layer.IsEstimated);
        Assert.Equal(CostLayerReferenceType.GoodsReceipt, layer.ReferenceType);

        // Assert: stock row updated with weighted average
        var stock = await db.InventoryStocks
            .IgnoreQueryFilters()
            .SingleAsync(s => s.ProductVariantId == variant.Id);
        Assert.Equal(10m, stock.QuantityOnHand);
        Assert.Equal(60m, stock.AverageCost);
        Assert.Equal(600m, stock.TotalCostValue);

        // Assert: ledger records cost
        var ledger = await db.InventoryLedger
            .IgnoreQueryFilters()
            .SingleAsync(l => l.ProductVariantId == variant.Id && l.MovementType == MovementType.GoodsReceipt);
        Assert.Equal(10m, ledger.QuantityChange);
        Assert.Equal(60m, ledger.UnitCost);
        Assert.Equal(600m, ledger.CostDelta);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Receive_SecondTimeAtHigherCost_RecomputesWeightedAverage()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        // Seed: existing stock row = 10 units at average 60.00 (as if backfilled
        // or from a prior receipt). Then receive 5 more units at 66.00.
        var (_, _, variant, _, po, poLine) =
            await SeedApprovedPo(db, tid, suffix, orderedQty: 15m, expectedCost: 66m);

        var existingStock = new InventoryStock
        {
            TenantId = tid,
            ProductVariantId = variant.Id,
            QuantityOnHand = 10m,
            AverageCost = 60m,
            TotalCostValue = 600m,
            LastUpdatedAt = DateTime.UtcNow,
        };
        db.InventoryStocks.Add(existingStock);
        await db.SaveChangesAsync();

        var handler = new GoodsReceipt_Create_Handler(
            db,
            NewTenant(tid, suffix),
            new TestUserContext(),
            new NoopAuditLog());

        var cmd = new GoodsReceipt_Create_Command
        {
            OperationKey = "gr-" + Guid.NewGuid().ToString("N"),
            PurchaseOrderId = po.Id,
            ReceivedDate = DateOnly.FromDateTime(DateTime.UtcNow),
            LineItems =
            {
                new GoodsReceipt_LineItem_Dto
                {
                    PurchaseOrderLineItemId = poLine.Id,
                    ReceivedQuantity = 5,
                    ActualCostPrice = 66m,
                }
            }
        };

        var result = await handler.Handle(cmd, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);

        // Expected weighted average: (10*60 + 5*66)/15 = (600+330)/15 = 930/15 = 62.00
        var stock = await db.InventoryStocks
            .IgnoreQueryFilters()
            .SingleAsync(s => s.ProductVariantId == variant.Id);
        Assert.Equal(15m, stock.QuantityOnHand);
        Assert.Equal(62m, stock.AverageCost);
        Assert.Equal(930m, stock.TotalCostValue);

        // Ledger unit cost = the RECEIPT cost (66.00), not the new average
        var newLedger = await db.InventoryLedger
            .IgnoreQueryFilters()
            .SingleAsync(l => l.ProductVariantId == variant.Id && l.MovementType == MovementType.GoodsReceipt);
        Assert.Equal(66m, newLedger.UnitCost);
        Assert.Equal(330m, newLedger.CostDelta);

        await tx.RollbackAsync();
    }

    // C4 final run (09 Dec 2026, Part A / VAL-TRADE-05 partial GRN): receiving
    // part of a PO line must leave the PO Approved so the rest can be received;
    // only the receipt that completes every line closes it.
    [PostgreSqlC1Fact]
    public async Task Receive_PartialThenRemainder_PoStaysApprovedUntilFullyReceived()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var (_, _, variant, _, po, poLine) =
            await SeedApprovedPo(db, tid, suffix, orderedQty: 10m, expectedCost: 66m);

        var handler = new GoodsReceipt_Create_Handler(
            db, NewTenant(tid, suffix), new TestUserContext(), new NoopAuditLog());

        GoodsReceipt_Create_Command Receive(int qty) => new()
        {
            OperationKey = "gr-" + Guid.NewGuid().ToString("N"),
            PurchaseOrderId = po.Id,
            ReceivedDate = DateOnly.FromDateTime(DateTime.UtcNow),
            LineItems =
            {
                new GoodsReceipt_LineItem_Dto
                {
                    PurchaseOrderLineItemId = poLine.Id,
                    ReceivedQuantity = qty,
                    ActualCostPrice = 66m,
                }
            }
        };

        // First receipt: 5 of 10.
        var first = await handler.Handle(Receive(5), CancellationToken.None);
        Assert.True(first.IsSuccess, first.Error);

        var afterFirst = await db.PurchaseOrders.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(p => p.Id == po.Id);
        Assert.Equal(PurchaseOrderStatus.Approved, afterFirst.Status);
        Assert.Null(afterFirst.ClosedAt);

        // More than pending is still refused.
        var over = await handler.Handle(Receive(6), CancellationToken.None);
        Assert.False(over.IsSuccess);

        // Remainder: 5 more completes the line and closes the PO.
        var second = await handler.Handle(Receive(5), CancellationToken.None);
        Assert.True(second.IsSuccess, second.Error);

        var afterSecond = await db.PurchaseOrders.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(p => p.Id == po.Id);
        Assert.Equal(PurchaseOrderStatus.Closed, afterSecond.Status);
        Assert.NotNull(afterSecond.ClosedAt);

        // Stock posted once per receipt: 5 + 5.
        var stock = await db.InventoryStocks.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(s => s.ProductVariantId == variant.Id);
        Assert.Equal(10m, stock.QuantityOnHand);
        Assert.Equal(2, await db.InventoryLedger.IgnoreQueryFilters()
            .CountAsync(l => l.ProductVariantId == variant.Id && l.MovementType == MovementType.GoodsReceipt));

        await tx.RollbackAsync();
    }
}
