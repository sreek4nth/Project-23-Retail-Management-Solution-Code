using BoutiquePOS.Application.Common.Purchasing;
using BoutiquePOS.Application.Features.GoodsReceipts.Create;
using BoutiquePOS.Application.Features.PurchaseOrders.Reconciliation;
using BoutiquePOS.Application.Features.Purchasing;
using BoutiquePOS.Application.Features.SupplierBills;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W3 slice 3 (NR-12, NR-14, NR-17; check W3-01): cost parts of a purchase - free units, line and bill
// discounts, freight, GST and rounding - are kept separately, the payable is the printed total, and the
// landed-cost allocation is frozen at posting under the costing settings.
//
// SYNTHETIC WORKSHEET - NOT ACCOUNTANT-APPROVED (DEC-04 open). The rule values below are chosen to
// exercise the mechanism only:
//   Bill DPD/C1 from a synthetic supplier, two lines:
//     A  emulsion  10 paid + 2 free @ 100.00 = 1000.00, GST 18% = 180.00
//     B  putty      5 paid        @  33.33 =  166.65, line discount 6.65 -> 160.00, GST 18% = 28.80
//     bill discount 50.00, freight 35.00, rounding +0.20      -> bill total 1354.00 (payable)
//   Rules set 1: free=spread, charges=by_value, gst=recoverable, remainder=separate
//     discount A 43.10 / B 6.90; freight A 30.17 / B 4.83; remainder 0.20 kept separate
//     landed A 987.07 -> 82.2558 per unit (12 units); landed B 157.93 -> 31.5860 per unit
//     check: 987.07 + 157.93 + GST left out 208.80 + 0.20 = 1354.00
//   Rules set 2: free=zero_cost, charges=by_quantity, gst=not_recoverable, remainder=largest_line
//     discount A 35.29 / B 14.71; freight A 24.71 / B 10.29; remainder 0.20 to A (12 units > 5)
//     landed A 1169.62 -> 116.9620 per paid unit (free at zero); landed B 184.38 -> 36.8760
//     check: 1169.62 + 184.38 + 0 + 0 = 1354.00
public class W3_PurchaseCosting_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private sealed class NoAudit : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description, Guid? entityId = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description, Guid? entityId = null) { }
    }

    private sealed record Seeded(TenantContext Tenant, As Owner, Guid SupplierId, Guid EmulsionId, Guid PuttyId);

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    private static async Task<Seeded> SeedAsync(DbContextOptions<BoutiqueDbContext> options, string label, params (string Key, string Value)[] rules)
    {
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, label + "-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), "BoutiqueOwner");

        await using var db = new BoutiqueDbContext(options, tenant);
        db.Users.Add(new User { Id = owner.UserId, TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true });
        var supplier = new Supplier { TenantId = tid, SupplierCode = "SUP-W3-3", Name = "Synthetic Paint Distributors", IsActive = true, CreatedByUserId = owner.UserId };
        var category = new Category { TenantId = tid, Name = "Paints" };
        var emulsion = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic emulsion 4L", ProductCode = "SEMU", HsnCode = "3209", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var putty = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic putty 1kg", ProductCode = "SPUT", HsnCode = "3214", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var emulsionV = new ProductVariant { TenantId = tid, ProductId = emulsion.Id, Sku = "SEMU-4L", CostPrice = 100m, SellingPrice = 160m, IsActive = true };
        var puttyV = new ProductVariant { TenantId = tid, ProductId = putty.Id, Sku = "SPUT-1KG", CostPrice = 33.33m, SellingPrice = 60m, IsActive = true };
        db.Suppliers.Add(supplier);
        db.Categories.Add(category);
        db.Products.AddRange(emulsion, putty);
        db.ProductVariants.AddRange(emulsionV, puttyV);
        foreach (var (key, value) in rules)
            db.ConfigurationValues.Add(new ConfigurationValue
            {
                TenantId = tid, Key = key, Level = ConfigLevel.Group, ScopeId = Guid.Empty,
                Value = value, Version = 1, IsCurrent = true, ChangedByUserId = owner.UserId,
            });
        await db.SaveChangesAsync();
        return new Seeded(tenant, owner, supplier.Id, emulsionV.Id, puttyV.Id);
    }

    private static PostDirectPurchase_Command WorksheetBill(Seeded s, int freeUnits = 2) => new()
    {
        OperationKey = "w3-cost-" + Guid.NewGuid().ToString("N")[..12],
        SupplierId = s.SupplierId,
        BillNumber = "DPD/C1",
        BillDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),
        BillDiscountAmount = 50.00m,
        FreightAmount = 35.00m,
        RoundingAmount = 0.20m,
        Lines = new List<DirectPurchaseLineInput>
        {
            new() { ProductVariantId = s.EmulsionId, Quantity = 10, FreeQuantity = freeUnits, UnitCost = 100.00m, TaxRate = 18m, TaxAmount = 180.00m },
            new() { ProductVariantId = s.PuttyId, Quantity = 5, UnitCost = 33.33m, LineDiscountAmount = 6.65m, TaxRate = 18m, TaxAmount = 28.80m },
        },
    };

    private static (string, string)[] RulesSet1 => new[]
    {
        (PurchaseCostingPolicy.FreeGoodsKey, "spread"), (PurchaseCostingPolicy.ChargesKey, "by_value"),
        (PurchaseCostingPolicy.GstKey, "recoverable"), (PurchaseCostingPolicy.RemainderKey, "separate"),
    };

    private static (string, string)[] RulesSet2 => new[]
    {
        (PurchaseCostingPolicy.FreeGoodsKey, "zero_cost"), (PurchaseCostingPolicy.ChargesKey, "by_quantity"),
        (PurchaseCostingPolicy.GstKey, "not_recoverable"), (PurchaseCostingPolicy.RemainderKey, "largest_line"),
    };

    [PostgreSqlC1Fact]
    public async Task Worksheet_rules_set_1_payable_stock_and_landed_cost_reconcile()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-cost-1", RulesSet1);
        await using var db = new BoutiqueDbContext(options, s.Tenant);

        var posted = await new PostDirectPurchase_Handler(db, s.Tenant, s.Owner, new NoAudit()).Handle(WorksheetBill(s), default);
        Assert.True(posted.IsSuccess, posted.Error);
        Assert.Equal(1354.00m, posted.Data!.GrandTotal);
        Assert.StartsWith("Allocated", posted.Data.CostingStatus);

        db.ChangeTracker.Clear();
        // Payable: the printed total, once.
        Assert.Equal(1354.00m, await db.SupplierLedgers.AsNoTracking().SumAsync(l => l.AmountDelta));

        // Stock: 10 paid + 2 free = 12 emulsion, value 1000 (spread: one layer of 12 at 83.3333); 5 putty.
        var emulsion = await db.InventoryStocks.AsNoTracking().SingleAsync(i => i.ProductVariantId == s.EmulsionId);
        Assert.Equal(12m, emulsion.QuantityOnHand);
        Assert.Equal(1000.00m, emulsion.TotalCostValue);
        var layers = await db.StockCostLayers.AsNoTracking().Where(l => l.ProductVariantId == s.EmulsionId).ToListAsync();
        Assert.Equal((12m, 83.3333m), (layers.Single().RemainingQuantity, layers.Single().UnitCost));
        Assert.Equal(5m, (await db.InventoryStocks.AsNoTracking().SingleAsync(i => i.ProductVariantId == s.PuttyId)).QuantityOnHand);

        // Worksheet: cost parts kept separately, allocation frozen with the rules used.
        var sheet = await new GetSupplierBillCosting_Handler(db, s.Tenant)
            .Handle(new GetSupplierBillCosting_Query { SupplierBillId = posted.Data.SupplierBillId }, default);
        Assert.True(sheet.IsSuccess, sheet.Error);
        var w = sheet.Data!;
        Assert.Equal((50.00m, 35.00m, 0m, 0.20m), (w.BillDiscountAmount, w.FreightAmount, w.OtherChargesAmount, w.RoundingAmount));
        Assert.Equal(1160.00m, w.SubTotal);   // after line discounts, before tax
        Assert.Equal(208.80m, w.TaxTotal);
        Assert.Contains("free_goods_cost=spread", w.CostingPolicy);
        Assert.True(w.IsAllocated);
        Assert.Equal(0.20m, w.AllocationRemainder);
        var a = w.Lines.Single(l => l.ProductVariantId == s.EmulsionId);
        var b = w.Lines.Single(l => l.ProductVariantId == s.PuttyId);
        Assert.Equal((2m, 43.10m, 30.17m, 0m, 987.07m, 82.2558m), (a.FreeQuantity, a.AllocatedBillDiscount!.Value, a.AllocatedCharges!.Value, a.IncludedTax!.Value, a.LandedValue!.Value, a.LandedUnitCost!.Value));
        Assert.Equal((6.65m, 6.90m, 4.83m, 157.93m, 31.5860m), (b.LineDiscountAmount, b.AllocatedBillDiscount!.Value, b.AllocatedCharges!.Value, b.LandedValue!.Value, b.LandedUnitCost!.Value));
        Assert.Equal(1354.00m, w.ReconciledTotal);
        Assert.Equal(0m, w.Difference);

        // Quantities: ordered 10, received 10 + 2 free, billed 10, nothing left to bill.
        var rec = await new PurchaseOrder_Reconciliation_Handler(db, s.Tenant)
            .Handle(new PurchaseOrder_Reconciliation_Query { PurchaseOrderId = posted.Data.PurchaseOrderId }, default);
        var line = rec.Data!.Lines.Single(l => l.ProductVariantId == s.EmulsionId);
        Assert.Equal((10m, 10m, 2m, 10m, 0m, 12m), (line.OrderedQuantity, line.ReceivedQuantity, line.FreeReceivedQuantity, line.BilledQuantity, line.NotBilledQuantity, line.NetReceivedQuantity));
    }

    [PostgreSqlC1Fact]
    public async Task Worksheet_rules_set_2_gives_different_frozen_values_from_the_same_bill()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-cost-2", RulesSet2);
        await using var db = new BoutiqueDbContext(options, s.Tenant);

        var posted = await new PostDirectPurchase_Handler(db, s.Tenant, s.Owner, new NoAudit()).Handle(WorksheetBill(s), default);
        Assert.True(posted.IsSuccess, posted.Error);
        Assert.Equal(1354.00m, posted.Data!.GrandTotal);

        db.ChangeTracker.Clear();
        // zero_cost: paid units in one layer at 100, free units in their own layer at 0.
        var layers = await db.StockCostLayers.AsNoTracking().Where(l => l.ProductVariantId == s.EmulsionId)
            .OrderByDescending(l => l.UnitCost).Select(l => new { l.RemainingQuantity, l.UnitCost }).ToListAsync();
        Assert.Equal(2, layers.Count);
        Assert.Equal((10m, 100m), (layers[0].RemainingQuantity, layers[0].UnitCost));
        Assert.Equal((2m, 0m), (layers[1].RemainingQuantity, layers[1].UnitCost));

        var w = (await new GetSupplierBillCosting_Handler(db, s.Tenant)
            .Handle(new GetSupplierBillCosting_Query { SupplierBillId = posted.Data.SupplierBillId }, default)).Data!;
        var a = w.Lines.Single(l => l.ProductVariantId == s.EmulsionId);
        var b = w.Lines.Single(l => l.ProductVariantId == s.PuttyId);
        Assert.Equal((35.29m, 24.71m, 180.00m, 0.20m, 1169.62m, 116.9620m),
            (a.AllocatedBillDiscount!.Value, a.AllocatedCharges!.Value, a.IncludedTax!.Value, a.AllocatedRemainder!.Value, a.LandedValue!.Value, a.LandedUnitCost!.Value));
        Assert.Equal((14.71m, 10.29m, 28.80m, 184.38m, 36.8760m),
            (b.AllocatedBillDiscount!.Value, b.AllocatedCharges!.Value, b.IncludedTax!.Value, b.LandedValue!.Value, b.LandedUnitCost!.Value));
        Assert.Equal(0m, w.AllocationRemainder);
        Assert.Equal(1354.00m, w.ReconciledTotal);

        // Changing a rule later does not reprice the posted bill (frozen values).
        var rule = await db.ConfigurationValues.SingleAsync(v => v.Key == PurchaseCostingPolicy.ChargesKey && v.IsCurrent);
        rule.Value = "by_value";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var again = (await new GetSupplierBillCosting_Handler(db, s.Tenant)
            .Handle(new GetSupplierBillCosting_Query { SupplierBillId = posted.Data.SupplierBillId }, default)).Data!;
        Assert.Equal(1169.62m, again.Lines.Single(l => l.ProductVariantId == s.EmulsionId).LandedValue);
        Assert.Contains("charges_allocation=by_quantity", again.CostingPolicy);
    }

    [PostgreSqlC1Fact]
    public async Task Without_rules_free_goods_are_refused_and_bills_post_unallocated()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-cost-none");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var handler = new PostDirectPurchase_Handler(db, s.Tenant, s.Owner, new NoAudit());

        // Free units need the free-goods rule (DEC-04a): refused, nothing is left behind.
        var refused = await handler.Handle(WorksheetBill(s), default);
        Assert.Equal(GoodsReceiptErrors.CostingRuleMissing, refused.Code);
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.PurchaseOrders.AsNoTracking().CountAsync());
        Assert.Equal(0, await db.SupplierLedgers.AsNoTracking().CountAsync());

        // Without free units the payable posts (the printed total is a fact) but nothing is allocated.
        var posted = await handler.Handle(WorksheetBill(s, freeUnits: 0), default);
        Assert.True(posted.IsSuccess, posted.Error);
        Assert.Equal(1354.00m, posted.Data!.GrandTotal);
        Assert.StartsWith("Not allocated: costing rule not set", posted.Data.CostingStatus);
        Assert.Contains("purchase.charges_allocation", posted.Data.CostingStatus);
        Assert.Contains("purchase.gst_in_cost", posted.Data.CostingStatus);

        db.ChangeTracker.Clear();
        Assert.Equal(1354.00m, await db.SupplierLedgers.AsNoTracking().SumAsync(l => l.AmountDelta));
        var w = (await new GetSupplierBillCosting_Handler(db, s.Tenant)
            .Handle(new GetSupplierBillCosting_Query { SupplierBillId = posted.Data.SupplierBillId }, default)).Data!;
        Assert.False(w.IsAllocated);
        Assert.Null(w.ReconciledTotal);
        Assert.All(w.Lines, l => Assert.Null(l.LandedValue));
        Assert.Equal(10m, (await db.InventoryStocks.AsNoTracking().SingleAsync(i => i.ProductVariantId == s.EmulsionId)).QuantityOnHand);
    }
}
