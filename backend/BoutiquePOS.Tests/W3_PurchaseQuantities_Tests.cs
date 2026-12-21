using BoutiquePOS.Application.Features.GoodsReceipts.Create;
using BoutiquePOS.Application.Features.Inventory.StockPlaces;
using BoutiquePOS.Application.Features.PurchaseOrders.Reconciliation;
using BoutiquePOS.Application.Features.PurchaseReturns;
using BoutiquePOS.Application.Features.Purchasing;
using BoutiquePOS.Application.Features.SupplierBills;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Identity;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W3 slice 2 (NR-11, NR-14, NR-17; part of check W3-01): ordered, received, billed and returned
// quantities are derived separately per order line; the goods receipt adds the stock and the supplier
// bill adds the payable, so receipt + bill never add stock twice; a direct purchase does both in one
// posting (stock once, payable once), replays by key and refuses a second copy of the same supplier
// bill; a supplier bill with a key replays. Synthetic data, committed under fresh tenants.
public class W3_PurchaseQuantities_Tests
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

    private const string ManagerPin = "2468";

    private sealed record Seeded(TenantContext Tenant, As Owner, As ManagerB, string ManagerEmail, Guid ShopA, Guid ShopB, Guid GodownB,
        Guid SupplierId, Guid VariantId, Guid PoId, Guid PoLineId);

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    // Shops S1 (main) and S2 with godown G2; the manager has ManageStock only in S2 and a PIN.
    // One item, no stock; an approved order for 10 units at 100.
    private static async Task<Seeded> SeedAsync(DbContextOptions<BoutiqueDbContext> options, string label)
    {
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, label + "-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), "BoutiqueOwner");
        var managerB = new As(Guid.NewGuid(), "StoreManager");
        var managerEmail = $"manager-{tid:N}@demo.test";

        await using var db = new BoutiqueDbContext(options, tenant);
        db.Users.AddRange(
            new User { Id = owner.UserId, TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true },
            new User
            {
                Id = managerB.UserId, TenantId = tid, Email = managerEmail, PasswordHash = "x", FullName = "Demo Manager", Role = UserRole.StoreManager, IsActive = true,
                PinHash = new PasswordHasher().Hash(ManagerPin), PinSetAt = DateTime.UtcNow,
            });
        var entity = new LegalEntity { TenantId = tid, Name = "Demo Paints Pvt Ltd" };
        var shopA = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "S1", Name = "Main shop" };
        var shopB = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "S2", Name = "Town shop" };
        var godownB = new Godown { TenantId = tid, ShopId = shopB.Id, Code = "G2", Name = "Town godown" };
        db.LegalEntities.Add(entity);
        db.Shops.AddRange(shopA, shopB);
        db.Godowns.Add(godownB);
        db.UserShopGrants.Add(new UserShopGrant
        {
            TenantId = tid, UserId = managerB.UserId, ShopId = shopB.Id, Capability = ShopCapability.ManageStock, GrantedByUserId = owner.UserId,
        });

        var supplier = new Supplier { TenantId = tid, SupplierCode = "SUP-W3-2", Name = "Demo Paint Distributors", IsActive = true, CreatedByUserId = owner.UserId };
        var category = new Category { TenantId = tid, Name = "Emulsion" };
        var product = new Product { TenantId = tid, CategoryId = category.Id, Name = "Demo emulsion 4L", ProductCode = "EMU4", HsnCode = "3209", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var variant = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "EMU-4L-WHT", CostPrice = 100m, SellingPrice = 160m, IsActive = true };
        var po = new PurchaseOrder { TenantId = tid, PoNumber = "PO-W3-2", Status = PurchaseOrderStatus.Approved, SupplierId = supplier.Id, CreatedByUserId = owner.UserId };
        var poLine = new PurchaseOrderLineItem
        {
            TenantId = tid, PurchaseOrderId = po.Id, ProductVariantId = variant.Id, OrderedQuantity = 10m, ExpectedCostPrice = 100m, LineTotal = 1000m,
        };
        po.LineItems.Add(poLine);
        db.Suppliers.Add(supplier);
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.PurchaseOrders.Add(po);
        await db.SaveChangesAsync();

        return new Seeded(tenant, owner, managerB, managerEmail, shopA.Id, shopB.Id, godownB.Id, supplier.Id, variant.Id, po.Id, poLine.Id);
    }

    private static string Key(string prefix) => prefix + "-" + Guid.NewGuid().ToString("N")[..12];

    private static PostDirectPurchase_Command Direct(Seeded s, string bill, int qty, string? key = null,
        StockLocationKind? kind = StockLocationKind.Godown, Guid? place = null) => new()
    {
        OperationKey = key ?? Key("w3-dp"),
        SupplierId = s.SupplierId,
        BillNumber = bill,
        BillDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),
        ReceivingKind = kind,
        ReceivingLocationId = kind is null ? null : place ?? s.GodownB,
        Lines = new List<DirectPurchaseLineInput>
        {
            new() { ProductVariantId = s.VariantId, Quantity = qty, UnitCost = 100m, TaxRate = 18m, TaxAmount = qty * 18m },
        },
    };

    private static async Task<decimal> CompanyAsync(BoutiqueDbContext db, Seeded s) =>
        await db.InventoryStocks.AsNoTracking().Where(i => i.ProductVariantId == s.VariantId).SumAsync(i => i.QuantityOnHand);

    private static async Task<decimal> AtAsync(BoutiqueDbContext db, Seeded s, StockLocationKind kind, Guid id)
    {
        var r = await new GetStockAtPlace_Handler(db, s.Tenant, s.Owner).Handle(new GetStockAtPlace_Query { Kind = kind, LocationId = id }, default);
        Assert.True(r.IsSuccess, r.Error);
        return r.Data!.Items.SingleOrDefault(i => i.ProductVariantId == s.VariantId)?.QuantityHere ?? 0m;
    }

    private static async Task<decimal> PayableAsync(BoutiqueDbContext db, Seeded s) =>
        await db.SupplierLedgers.AsNoTracking().Where(l => l.SupplierId == s.SupplierId).SumAsync(l => l.AmountDelta);

    private static async Task AssertBalancedAsync(BoutiqueDbContext db, Seeded s)
    {
        var placed = await db.LocationStocks.AsNoTracking().Where(l => l.ProductVariantId == s.VariantId).SumAsync(l => l.QuantityOnHand);
        Assert.Equal(await CompanyAsync(db, s), placed);
    }

    [PostgreSqlC1Fact]
    public async Task Order_receipt_bill_and_return_quantities_are_derived_separately()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-qty");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var audit = new NoAudit();

        // Receive 6 of 10 at S2's godown.
        var receipt = await new GoodsReceipt_Create_Handler(db, s.Tenant, s.Owner, audit).Handle(new GoodsReceipt_Create_Command
        {
            OperationKey = Key("w3-gr"), PurchaseOrderId = s.PoId, ReceivedDate = DateOnly.FromDateTime(DateTime.UtcNow),
            ReceivingKind = StockLocationKind.Godown, ReceivingLocationId = s.GodownB,
            LineItems = new List<GoodsReceipt_LineItem_Dto> { new() { PurchaseOrderLineItemId = s.PoLineId, ReceivedQuantity = 6, ActualCostPrice = 100m } },
        }, default);
        Assert.True(receipt.IsSuccess, receipt.Error);
        db.ChangeTracker.Clear();
        var grLineId = await db.GoodsReceiptLineItems.AsNoTracking().Where(g => g.GoodsReceiptId == receipt.Data!.GoodsReceiptId).Select(g => g.Id).SingleAsync();
        Assert.Equal(6m, await CompanyAsync(db, s));
        Assert.Equal(0m, await PayableAsync(db, s));   // a receipt adds stock, no payable

        // Bill 4 of the 6 received (with a key): payable once, no stock.
        var billCommand = new PostSupplierBill_Command
        {
            OperationKey = Key("w3-bill"), SupplierId = s.SupplierId, PurchaseOrderId = s.PoId, BillNumber = "DPD/1001",
            BillDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Lines = new List<PostSupplierBill_LineInput>
            {
                new() { LineNumber = 1, ProductVariantId = s.VariantId, BilledQuantity = 4m, BilledUnitCost = 100m, LineTaxRate = 0.18m, LineTaxAmount = 72m, MatchedGoodsReceiptLineItemId = grLineId },
            },
        };
        var bill = await new PostSupplierBill_Handler(db, s.Tenant, s.Owner, audit).Handle(billCommand, default);
        Assert.True(bill.IsSuccess, bill.Error);
        Assert.Equal("DiscrepancyPendingApproval", bill.Data!.Lines.Single().MatchState);   // 4 billed vs 6 received (C4 3-way match)

        // Return 1 unit of that receipt (manager approval with PIN).
        db.ChangeTracker.Clear();
        var ret = await new PostPurchaseReturn_Handler(db, s.Tenant, s.Owner, new PasswordHasher(), audit).Handle(new PostPurchaseReturn_Command
        {
            SupplierId = s.SupplierId, GoodsReceiptId = receipt.Data!.GoodsReceiptId, ReturnDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Reason = "Damaged tin", ManagerEmail = s.ManagerEmail, Pin = ManagerPin, OperationKey = Key("w3-pr"),
            Lines = new List<PostPurchaseReturn_LineInput> { new() { LineNumber = 1, ProductVariantId = s.VariantId, GoodsReceiptLineItemId = grLineId, ReturnedQuantity = 1m } },
        }, default);
        Assert.True(ret.IsSuccess, ret.Error);

        db.ChangeTracker.Clear();
        var rec = await new PurchaseOrder_Reconciliation_Handler(db, s.Tenant).Handle(new PurchaseOrder_Reconciliation_Query { PurchaseOrderId = s.PoId }, default);
        Assert.True(rec.IsSuccess, rec.Error);
        var line = rec.Data!.Lines.Single();
        Assert.Equal(10m, line.OrderedQuantity);
        Assert.Equal(6m, line.ReceivedQuantity);
        Assert.Equal(4m, line.PendingQuantity);
        Assert.Equal(0m, line.BilledQuantity);          // the 4-unit bill waits for a discrepancy decision
        Assert.Equal(4m, line.BillingOnHoldQuantity);
        Assert.Equal(6m, line.NotBilledQuantity);
        Assert.Equal(1m, line.ReturnedQuantity);
        Assert.Equal(5m, line.NetReceivedQuantity);
        Assert.False(rec.Data.IsDirectPurchase);

        // Stock: 6 received - 1 returned, both at the godown; the bill added none.
        Assert.Equal(5m, await CompanyAsync(db, s));
        Assert.Equal(5m, await AtAsync(db, s, StockLocationKind.Godown, s.GodownB));
        await AssertBalancedAsync(db, s);
        Assert.Equal(1, await db.InventoryLedger.AsNoTracking().CountAsync(l => l.MovementType == MovementType.GoodsReceipt));
    }

    [PostgreSqlC1Fact]
    public async Task A_matching_bill_after_a_receipt_adds_the_payable_once_and_no_stock_and_replays_by_key()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-bill-key");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var audit = new NoAudit();

        var receipt = await new GoodsReceipt_Create_Handler(db, s.Tenant, s.Owner, audit).Handle(new GoodsReceipt_Create_Command
        {
            OperationKey = Key("w3-gr"), PurchaseOrderId = s.PoId, ReceivedDate = DateOnly.FromDateTime(DateTime.UtcNow),
            LineItems = new List<GoodsReceipt_LineItem_Dto> { new() { PurchaseOrderLineItemId = s.PoLineId, ReceivedQuantity = 10, ActualCostPrice = 100m } },
        }, default);
        Assert.True(receipt.IsSuccess, receipt.Error);
        db.ChangeTracker.Clear();
        var grLineId = await db.GoodsReceiptLineItems.AsNoTracking().Select(g => g.Id).SingleAsync();

        PostSupplierBill_Command Bill(string key, decimal tax = 180m) => new()
        {
            OperationKey = key, SupplierId = s.SupplierId, PurchaseOrderId = s.PoId, BillNumber = "DPD/2001",
            BillDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Lines = new List<PostSupplierBill_LineInput>
            {
                new() { LineNumber = 1, ProductVariantId = s.VariantId, BilledQuantity = 10m, BilledUnitCost = 100m, LineTaxRate = 0.18m, LineTaxAmount = tax, MatchedGoodsReceiptLineItemId = grLineId },
            },
        };
        var first = await new PostSupplierBill_Handler(db, s.Tenant, s.Owner, audit).Handle(Bill("w3-bill-fixed-1"), default);
        Assert.True(first.IsSuccess, first.Error);
        Assert.Equal("Posted", first.Data!.State);
        Assert.Equal(1180m, first.Data.GrandTotal);

        db.ChangeTracker.Clear();
        var replay = await new PostSupplierBill_Handler(db, s.Tenant, s.Owner, audit).Handle(Bill("w3-bill-fixed-1"), default);
        Assert.True(replay.IsSuccess && replay.Data!.IsReplay, replay.Error);
        Assert.Equal(first.Data.SupplierBillId, replay.Data.SupplierBillId);
        var conflict = await new PostSupplierBill_Handler(db, s.Tenant, s.Owner, audit).Handle(Bill("w3-bill-fixed-1", 181m), default);
        Assert.Equal(PostSupplierBill_Handler.KeyConflictCode, conflict.Code);
        // A new key for the same supplier bill number is refused (C4 duplicate check, now under a lock).
        db.ChangeTracker.Clear();
        var again = await new PostSupplierBill_Handler(db, s.Tenant, s.Owner, audit).Handle(Bill(Key("w3-bill")), default);
        Assert.False(again.IsSuccess);

        db.ChangeTracker.Clear();
        Assert.Equal(10m, await CompanyAsync(db, s));
        Assert.Equal(1180m, await PayableAsync(db, s));
        Assert.Equal(1, await db.SupplierBills.AsNoTracking().CountAsync());
        var rec = await new PurchaseOrder_Reconciliation_Handler(db, s.Tenant).Handle(new PurchaseOrder_Reconciliation_Query { PurchaseOrderId = s.PoId }, default);
        var line = rec.Data!.Lines.Single();
        Assert.Equal((10m, 10m, 0m, 0m), (line.ReceivedQuantity, line.BilledQuantity, line.NotBilledQuantity, line.ReturnedQuantity));
    }

    [PostgreSqlC1Fact]
    public async Task A_direct_purchase_adds_stock_once_and_the_payable_once()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-direct");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var audit = new NoAudit();
        PostDirectPurchase_Handler Handler(ICurrentUserContext user) => new(db, s.Tenant, user, audit);

        var first = await Handler(s.ManagerB).Handle(Direct(s, "DPD/3001", 12, "w3-dp-fixed-key-1"), default);
        Assert.True(first.IsSuccess, first.Error);
        Assert.StartsWith("DP/", first.Data!.PurchaseNumber);
        Assert.Equal("Posted", first.Data.BillState);
        Assert.Equal(1416m, first.Data.GrandTotal);   // 12 x 100 + 216 GST as billed
        Assert.StartsWith("G2", first.Data.ReceivingLabel);
        Assert.Equal(0.18m, await db.SupplierBillLineItems.AsNoTracking().Select(l => l.LineTaxRate).SingleAsync());   // 18% stored as a fraction

        // Lost answer: the same request replays; a changed request with the key is refused.
        db.ChangeTracker.Clear();
        var replay = await Handler(s.ManagerB).Handle(Direct(s, "DPD/3001", 12, "w3-dp-fixed-key-1"), default);
        Assert.True(replay.IsSuccess && replay.Data!.IsReplay, replay.Error);
        Assert.Equal(first.Data.SupplierBillId, replay.Data.SupplierBillId);
        var changed = await Handler(s.ManagerB).Handle(Direct(s, "DPD/3001", 11, "w3-dp-fixed-key-1"), default);
        Assert.Equal(DirectPurchaseErrors.KeyConflict, changed.Code);

        // The same supplier bill again under a new key is refused; nothing is added.
        db.ChangeTracker.Clear();
        var duplicate = await Handler(s.Owner).Handle(Direct(s, "DPD/3001", 12), default);
        Assert.Equal(DirectPurchaseErrors.Duplicate, duplicate.Code);

        // No stock permission for the receiving shop: refused and nothing is left behind.
        db.ChangeTracker.Clear();
        var denied = await Handler(s.ManagerB).Handle(Direct(s, "DPD/3002", 5, kind: StockLocationKind.Shop, place: s.ShopA), default);
        Assert.Equal(GoodsReceiptErrors.Forbidden, denied.Code);

        db.ChangeTracker.Clear();
        Assert.Equal(12m, await CompanyAsync(db, s));
        Assert.Equal(12m, await AtAsync(db, s, StockLocationKind.Godown, s.GodownB));
        await AssertBalancedAsync(db, s);
        Assert.Equal(1416m, await PayableAsync(db, s));
        Assert.Equal(1, await db.SupplierBills.AsNoTracking().CountAsync());
        Assert.Equal(1, await db.GoodsReceipts.AsNoTracking().CountAsync());
        Assert.Equal(1, await db.PurchaseOrders.AsNoTracking().CountAsync(p => p.IsDirectPurchase));
        Assert.Equal(1, await db.InventoryLedger.AsNoTracking().CountAsync(l => l.MovementType == MovementType.GoodsReceipt));

        var rec = await new PurchaseOrder_Reconciliation_Handler(db, s.Tenant)
            .Handle(new PurchaseOrder_Reconciliation_Query { PurchaseOrderId = first.Data.PurchaseOrderId }, default);
        Assert.True(rec.Data!.IsDirectPurchase);
        Assert.Equal(PurchaseOrderStatus.Closed, rec.Data.Status);
        var line = rec.Data.Lines.Single();
        Assert.Equal((12m, 12m, 12m, 0m, 0m), (line.OrderedQuantity, line.ReceivedQuantity, line.BilledQuantity, line.NotBilledQuantity, line.PendingQuantity));
    }
}
