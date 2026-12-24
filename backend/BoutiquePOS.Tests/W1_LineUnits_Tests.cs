using BoutiquePOS.Application.Features.Inventory.StockEntry;
using BoutiquePOS.Application.Features.PurchaseOrders.Create;
using BoutiquePOS.Application.Features.PurchaseOrders.Update;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;
using SupplierEntity = BoutiquePOS.Domain.Entities.Supplier.Supplier;

namespace BoutiquePOS.Tests;

// W1 slice 6c: Stock Entry and PO lines can take a quantity in another unit of the item.
// Stock stays in the base unit; the typed unit, factor and quantity are saved; cost stays per base unit.
public class W1_LineUnits_Tests
{
    private sealed class TestUser : ICurrentUserContext
    {
        public Guid UserId { get; set; } = Guid.NewGuid();
        public Guid TenantId { get; set; }
        public string Email => "owner@test";
        public string Role => "BoutiqueOwner";
    }

    private sealed class NoAudit : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description,
            Guid? entityId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description, Guid? entityId = null) { }
    }

    private sealed record World(BoutiqueDbContext Db, TenantContext Tenant, Guid TenantId, Guid VariantId,
        Guid PlainVariantId, Guid SupplierId, Guid Pcs, Guid Box, Guid Kg);

    // Variant with base PCS and BOX = 12 PCS; KG exists but is not set on the item;
    // a second variant has no units. Rolls back.
    private static async Task WithWorld(Func<World, Task> test)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);

        var tenantId = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tenantId, "w1-lunit-" + tenantId.ToString("N")[..8]);
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var category = new Category { TenantId = tenantId, Name = "Paints" };
        var product = new Product { TenantId = tenantId, CategoryId = category.Id, Name = "Primer", ProductCode = "PR1", GstRate = 18m };
        var variant = new ProductVariant { TenantId = tenantId, ProductId = product.Id, Sku = "PR1-1L", CostPrice = 50m, SellingPrice = 80m };
        var plain = new ProductVariant { TenantId = tenantId, ProductId = product.Id, Sku = "PR1-4L", CostPrice = 150m, SellingPrice = 240m };
        var pcs = new UnitOfMeasure { TenantId = tenantId, Code = "PCS", Name = "Pieces", DecimalPlaces = 0 };
        var box = new UnitOfMeasure { TenantId = tenantId, Code = "BOX", Name = "Box", DecimalPlaces = 1 };
        var kg = new UnitOfMeasure { TenantId = tenantId, Code = "KG", Name = "Kilogram", DecimalPlaces = 3 };
        var supplier = new SupplierEntity { TenantId = tenantId, SupplierCode = "SUP1", Name = "Supplier", CreatedByUserId = Guid.NewGuid() };
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.AddRange(variant, plain);
        db.UnitsOfMeasure.AddRange(pcs, box, kg);
        db.Suppliers.Add(supplier);
        db.ProductVariantUnits.AddRange(
            new ProductVariantUnit { TenantId = tenantId, ProductVariantId = variant.Id, UnitOfMeasureId = pcs.Id, Factor = 1m, IsBase = true },
            new ProductVariantUnit { TenantId = tenantId, ProductVariantId = variant.Id, UnitOfMeasureId = box.Id, Factor = 12m });
        await db.SaveChangesAsync();

        await test(new World(db, tenant, tenantId, variant.Id, plain.Id, supplier.Id, pcs.Id, box.Id, kg.Id));
    }

    private static Task<BoutiquePOS.Application.Common.Result<AddStockEntry_Response>> Enter(World w, Guid variantId,
        int quantity, Guid? unitId = null, decimal? entered = null) =>
        new AddStockEntry_Handler(w.Db, w.Tenant, new TestUser { TenantId = w.TenantId }, new NoAudit()).Handle(new AddStockEntry_Command
        {
            ProductVariantId = variantId, Quantity = quantity, CostPrice = 8.5m, UnitId = unitId, EnteredQuantity = entered,
            EntryDate = DateOnly.FromDateTime(DateTime.UtcNow), OperationKey = Guid.NewGuid().ToString(),   // W6-0a
        }, default);

    [PostgreSqlC1Fact]
    public Task Stock_entry_in_boxes_adds_base_pieces_and_saves_the_unit() => WithWorld(async w =>
    {
        var result = await Enter(w, w.VariantId, quantity: 999, unitId: w.Box, entered: 2.5m); // client quantity is ignored
        Assert.True(result.IsSuccess, result.Error);

        var entry = await w.Db.StockEntries.AsNoTracking().SingleAsync(e => e.Id == result.Data!.StockEntryId);
        Assert.Equal(30, entry.Quantity);               // 2.5 BOX x 12 = 30 PCS
        Assert.Equal("BOX", entry.EnteredUnitCode);
        Assert.Equal(12m, entry.EnteredUnitFactor);
        Assert.Equal(2.5m, entry.EnteredQuantity);
        Assert.Equal(8.5m, entry.CostPrice);           // cost stays per PCS

        var stock = await w.Db.InventoryStocks.AsNoTracking().SingleAsync(s => s.ProductVariantId == w.VariantId);
        Assert.Equal(30m, stock.QuantityOnHand);
        Assert.Equal(255m, stock.TotalCostValue);       // 30 x 8.50
    });

    [PostgreSqlC1Fact]
    public Task Later_factor_change_does_not_change_the_saved_entry() => WithWorld(async w =>
    {
        var result = await Enter(w, w.VariantId, 0, w.Box, 1m);
        var boxRow = await w.Db.ProductVariantUnits.SingleAsync(x => x.ProductVariantId == w.VariantId && x.UnitOfMeasureId == w.Box);
        boxRow.Factor = 24m;
        await w.Db.SaveChangesAsync();

        var entry = await w.Db.StockEntries.AsNoTracking().SingleAsync(e => e.Id == result.Data!.StockEntryId);
        Assert.Equal(12, entry.Quantity);
        Assert.Equal(12m, entry.EnteredUnitFactor);
    });

    [PostgreSqlC1Fact]
    public Task Quantities_that_do_not_convert_or_units_not_on_the_item_are_refused() => WithWorld(async w =>
    {
        Assert.Equal("INVALID_UNIT_QUANTITY", (await Enter(w, w.VariantId, 0, w.Box, 0.25m)).Code); // BOX allows 1 decimal
        Assert.Equal("INVALID_UNIT_QUANTITY", (await Enter(w, w.VariantId, 0, w.Kg, 1m)).Code);    // KG not set on the item
        Assert.Equal("INVALID_UNIT_QUANTITY", (await Enter(w, w.PlainVariantId, 0, w.Pcs, 1m)).Code); // item has no units
        Assert.Empty(await w.Db.StockEntries.AsNoTracking().ToListAsync());
    });

    [PostgreSqlC1Fact]
    public Task Without_a_unit_stock_entry_works_as_before() => WithWorld(async w =>
    {
        var result = await Enter(w, w.PlainVariantId, 5);
        Assert.True(result.IsSuccess, result.Error);
        var entry = await w.Db.StockEntries.AsNoTracking().SingleAsync(e => e.Id == result.Data!.StockEntryId);
        Assert.Equal(5, entry.Quantity);
        Assert.Null(entry.EnteredUnitCode);
        Assert.Null(entry.EnteredUnitFactor);
        Assert.Null(entry.EnteredQuantity);
    });

    [PostgreSqlC1Fact]
    public Task Purchase_order_lines_convert_and_keep_the_unit_on_create_and_update() => WithWorld(async w =>
    {
        var created = await new PurchaseOrder_Create_Handler(w.Db, w.Tenant, new TestUser { TenantId = w.TenantId }, new NoAudit())
            .Handle(new PurchaseOrder_Create_Command
            {
                SupplierId = w.SupplierId, OrderDate = DateOnly.FromDateTime(DateTime.UtcNow),
                LineItems =
                {
                    new PurchaseOrder_LineItem_Dto { ProductVariantId = w.VariantId, UnitId = w.Box, EnteredQuantity = 3m, ExpectedCostPrice = 8.5m },
                    new PurchaseOrder_LineItem_Dto { ProductVariantId = w.PlainVariantId, OrderedQuantity = 4, ExpectedCostPrice = 150m },
                },
            }, default);
        Assert.True(created.IsSuccess, created.Error);

        var lines = await w.Db.PurchaseOrderLineItems.AsNoTracking().Where(l => l.PurchaseOrderId == created.Data!.PurchaseOrderId).ToListAsync();
        var boxLine = lines.Single(l => l.ProductVariantId == w.VariantId);
        Assert.Equal(36m, boxLine.OrderedQuantity);   // 3 BOX = 36 PCS
        Assert.Equal(306m, boxLine.LineTotal);        // 36 x 8.50
        Assert.Equal("BOX", boxLine.EnteredUnitCode);
        Assert.Equal(3m, boxLine.EnteredQuantity);
        Assert.Null(lines.Single(l => l.ProductVariantId == w.PlainVariantId).EnteredUnitCode);

        var badUpdate = await new PurchaseOrder_Update_Handler(w.Db, w.Tenant, new NoAudit()).Handle(new PurchaseOrder_Update_Command
        {
            PurchaseOrderId = created.Data!.PurchaseOrderId, SupplierId = w.SupplierId, OrderDate = DateOnly.FromDateTime(DateTime.UtcNow),
            LineItems = { new PurchaseOrder_LineItem_Dto { ProductVariantId = w.VariantId, UnitId = w.Box, EnteredQuantity = 0.25m, ExpectedCostPrice = 8.5m } },
        }, default);
        Assert.Equal("INVALID_UNIT_QUANTITY", badUpdate.Code);
        Assert.StartsWith("Line 1:", badUpdate.Error);
        Assert.Equal(2, await w.Db.PurchaseOrderLineItems.AsNoTracking().CountAsync(l => l.PurchaseOrderId == created.Data.PurchaseOrderId)); // unchanged
    });
}
