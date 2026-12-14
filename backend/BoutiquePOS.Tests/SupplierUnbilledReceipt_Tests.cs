using BoutiquePOS.Application.Features.Reports.SupplierPayables;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class SupplierUnbilledReceipt_Tests
{
    private static string ConnectionString =>
        Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
        ?? throw new InvalidOperationException("Set ConnectionStrings__DefaultConnection to the boutiquepos_c1 test database.");

    private class TestTenantContext : ITenantContext
    {
        public Guid TenantId { get; set; }
        public string TenantSlug => "test";
        public bool IsResolved => true;
    }

    private static BoutiqueDbContext NewDb(Guid tid)
    {
        var opts = new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(ConnectionString).Options;
        return new BoutiqueDbContext(opts, new TestTenantContext { TenantId = tid });
    }

    [Fact]
    public async Task UnbilledReceipt_IsSeparate_AndNotInPayable()
    {
        var tid = Guid.NewGuid();
        using var db = NewDb(tid);
        var sfx = Guid.NewGuid().ToString("N")[..6];

        var supplier = new BoutiquePOS.Domain.Entities.Supplier.Supplier
        {
            TenantId = tid, SupplierCode = "SUP-" + sfx, Name = "S-" + sfx, CreatedByUserId = Guid.NewGuid(),
        };
        var cat = new Category { TenantId = tid, Name = "Cat-" + sfx };
        var prod = new Product { TenantId = tid, Name = "P-" + sfx, ProductCode = "PC-" + sfx, HsnCode = "6109", CategoryId = cat.Id };
        var variant = new ProductVariant { TenantId = tid, ProductId = prod.Id, Sku = "SKU-" + sfx, CostPrice = 0m, SellingPrice = 100m };
        var po = new PurchaseOrder
        {
            TenantId = tid, PoNumber = "PO-" + sfx, Status = PurchaseOrderStatus.Approved,
            SupplierId = supplier.Id, CreatedByUserId = Guid.NewGuid(),
        };
        var poLine = new PurchaseOrderLineItem
        {
            TenantId = tid, PurchaseOrderId = po.Id, ProductVariantId = variant.Id,
            OrderedQuantity = 10m, ExpectedCostPrice = 60m, LineTotal = 600m,
        };
        po.LineItems.Add(poLine);
        db.Categories.Add(cat);
        db.Products.Add(prod);
        db.ProductVariants.Add(variant);
        db.Suppliers.Add(supplier);
        db.PurchaseOrders.Add(po);
        await db.SaveChangesAsync();

        var gr = new GoodsReceipt
        {
            TenantId = tid, PurchaseOrderId = po.Id, ReceiptNumber = "GR-" + sfx,
            ReceivedDate = DateOnly.FromDateTime(DateTime.UtcNow), ReceivedByUserId = Guid.NewGuid(),
        };
        var grLine = new GoodsReceiptLineItem
        {
            TenantId = tid, PurchaseOrderLineItemId = poLine.Id, ReceivedQuantity = 10m, ActualCostPrice = 60m,
        };
        gr.LineItems.Add(grLine);
        db.GoodsReceipts.Add(gr);
        await db.SaveChangesAsync();

        var bill = new SupplierBill
        {
            TenantId = tid, SupplierId = supplier.Id, PurchaseOrderId = po.Id, BillNumber = "B-" + sfx,
            BillDate = DateOnly.FromDateTime(DateTime.UtcNow), ReceivedDate = DateTime.UtcNow,
            State = SupplierBillState.Posted, SubTotal = 240m, GrandTotal = 240m,
        };
        bill.Lines.Add(new SupplierBillLineItem
        {
            TenantId = tid, LineNumber = 1, ProductVariantId = variant.Id,
            BilledQuantity = 4m, BilledUnitCost = 60m, LineSubTotal = 240m, LineTotal = 240m,
            MatchedGoodsReceiptLineItemId = grLine.Id, MatchState = SupplierBillLineMatchState.Matched,
            MatchedQuantity = 4m, MatchedUnitCost = 60m,
        });
        db.SupplierBills.Add(bill);
        await db.SaveChangesAsync();

        var r = await new GetSupplierPayablesReport_Handler(db, new TestTenantContext { TenantId = tid })
            .Handle(new GetSupplierPayablesReport_Query(), CancellationToken.None);

        var row = Assert.Single(r.Data!.Rows);
        Assert.Equal(360m, row.UnbilledReceiptValue);
        Assert.Equal(0m, row.PayableBalance);
        Assert.Equal(0m, r.Data.TotalPayable);
        Assert.Equal(360m, r.Data.TotalUnbilledReceiptValue);

        // C4 final run (B.12, G-04): 2 of the 6 unbilled units go back to the supplier
        // by a posted purchase return -> they are no longer awaiting a bill.
        var ret = new PurchaseReturn
        {
            TenantId = tid, SupplierId = supplier.Id, GoodsReceiptId = gr.Id, ReturnNumber = "PRN-" + sfx,
            ReturnDate = DateOnly.FromDateTime(DateTime.UtcNow), Reason = "Damaged",
            State = PurchaseReturnState.Posted, PostedAt = DateTime.UtcNow,
            TotalQuantity = 2m, TotalCostValue = 120m,
        };
        ret.Lines.Add(new PurchaseReturnLineItem
        {
            TenantId = tid, LineNumber = 1, ProductVariantId = variant.Id, GoodsReceiptLineItemId = grLine.Id,
            ReturnedQuantity = 2m, UnitCost = 60m, CostValue = 120m,
        });
        db.PurchaseReturns.Add(ret);
        await db.SaveChangesAsync();

        var afterReturn = await new GetSupplierPayablesReport_Handler(db, new TestTenantContext { TenantId = tid })
            .Handle(new GetSupplierPayablesReport_Query(), CancellationToken.None);
        Assert.Equal(240m, Assert.Single(afterReturn.Data!.Rows).UnbilledReceiptValue);
    }

    // C4 final run (E.7, G-10): a Disputed bill (no ledger row yet) does not remove
    // its Matched lines from "unbilled" - otherwise their value is in neither column.
    [Fact]
    public async Task DisputedBill_MatchedLines_StayUnbilled_UntilBillPosts()
    {
        var tid = Guid.NewGuid();
        using var db = NewDb(tid);
        var sfx = Guid.NewGuid().ToString("N")[..6];

        var supplier = new BoutiquePOS.Domain.Entities.Supplier.Supplier
        {
            TenantId = tid, SupplierCode = "SUP-" + sfx, Name = "S-" + sfx, CreatedByUserId = Guid.NewGuid(),
        };
        var cat = new Category { TenantId = tid, Name = "Cat-" + sfx };
        var prod = new Product { TenantId = tid, Name = "P-" + sfx, ProductCode = "PC-" + sfx, HsnCode = "6109", CategoryId = cat.Id };
        var variant = new ProductVariant { TenantId = tid, ProductId = prod.Id, Sku = "SKU-" + sfx, CostPrice = 0m, SellingPrice = 100m };
        var po = new PurchaseOrder
        {
            TenantId = tid, PoNumber = "PO-" + sfx, Status = PurchaseOrderStatus.Approved,
            SupplierId = supplier.Id, CreatedByUserId = Guid.NewGuid(),
        };
        var poLine = new PurchaseOrderLineItem
        {
            TenantId = tid, PurchaseOrderId = po.Id, ProductVariantId = variant.Id,
            OrderedQuantity = 2m, ExpectedCostPrice = 66m, LineTotal = 132m,
        };
        po.LineItems.Add(poLine);
        db.Categories.Add(cat); db.Products.Add(prod); db.ProductVariants.Add(variant);
        db.Suppliers.Add(supplier); db.PurchaseOrders.Add(po);
        await db.SaveChangesAsync();

        var gr = new GoodsReceipt
        {
            TenantId = tid, PurchaseOrderId = po.Id, ReceiptNumber = "GR-" + sfx,
            ReceivedDate = DateOnly.FromDateTime(DateTime.UtcNow), ReceivedByUserId = Guid.NewGuid(),
        };
        var grLine = new GoodsReceiptLineItem
        {
            TenantId = tid, PurchaseOrderLineItemId = poLine.Id, ReceivedQuantity = 2m, ActualCostPrice = 66m,
        };
        gr.LineItems.Add(grLine);
        db.GoodsReceipts.Add(gr);
        await db.SaveChangesAsync();

        var bill = new SupplierBill
        {
            TenantId = tid, SupplierId = supplier.Id, PurchaseOrderId = po.Id, BillNumber = "B-" + sfx,
            BillDate = DateOnly.FromDateTime(DateTime.UtcNow), ReceivedDate = DateTime.UtcNow,
            State = SupplierBillState.Disputed, SubTotal = 132m, GrandTotal = 132m,
        };
        bill.Lines.Add(new SupplierBillLineItem
        {
            TenantId = tid, LineNumber = 1, ProductVariantId = variant.Id,
            BilledQuantity = 2m, BilledUnitCost = 66m, LineSubTotal = 132m, LineTotal = 132m,
            MatchedGoodsReceiptLineItemId = grLine.Id, MatchState = SupplierBillLineMatchState.Matched,
            MatchedQuantity = 2m, MatchedUnitCost = 66m,
        });
        db.SupplierBills.Add(bill);
        await db.SaveChangesAsync();

        var r = await new GetSupplierPayablesReport_Handler(db, new TestTenantContext { TenantId = tid })
            .Handle(new GetSupplierPayablesReport_Query(), CancellationToken.None);

        var row = Assert.Single(r.Data!.Rows);
        Assert.Equal(0m, row.PayableBalance);           // bill not posted: no ledger row
        Assert.Equal(132m, row.UnbilledReceiptValue);   // so the received goods are still unbilled
    }
}
