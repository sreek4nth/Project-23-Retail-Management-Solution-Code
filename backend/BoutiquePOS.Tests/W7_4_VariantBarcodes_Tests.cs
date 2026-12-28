using System.Reflection;
using BoutiquePOS.API.Authorization;
using BoutiquePOS.API.Controllers;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Features.Billing.ProductSearch;
using BoutiquePOS.Application.Features.Catalog.Barcodes;
using BoutiquePOS.Application.Features.Units;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using BoutiquePOS.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W7-4 (GAP-W7-003): barcodes of an existing item - add, correct, remove; no duplicate or ambiguous barcode;
// barcode in one of the item's units; audit; scan, billing and stock afterwards; saved bills unchanged.
public class W7_4_VariantBarcodes_Tests
{
    // -- Roles (no database) ----------------------------------------------------------------
    [Theory]
    [InlineData(nameof(VariantBarcodesController.Get), PolicyNames.RequireCashier)]
    [InlineData(nameof(VariantBarcodesController.Add), PolicyNames.RequireManager)]
    [InlineData(nameof(VariantBarcodesController.Update), PolicyNames.RequireManager)]
    [InlineData(nameof(VariantBarcodesController.Remove), PolicyNames.RequireManager)]
    public void Only_owner_and_manager_change_barcodes_everyone_reads(string action, string policy)
    {
        var method = typeof(VariantBarcodesController).GetMethod(action)!;
        Assert.Equal(policy, method.GetCustomAttribute<AuthorizeAttribute>()!.Policy);
    }

    // -- Barcode text (no database) ---------------------------------------------------------
    [Theory]
    [InlineData("  8901234567890 ", "8901234567890")]
    [InlineData("0012345", "0012345")]          // leading zeros kept
    [InlineData("AB-12/X", "AB-12/X")]
    public void Clean_keeps_the_barcode_as_printed(string raw, string expected)
    {
        var (value, error) = VariantBarcodeRules.Clean(raw);
        Assert.Null(error);
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("890 123")]                      // a space inside
    [InlineData("89\t01")]
    [InlineData("890é1")]
    public void Clean_refuses_empty_or_unprintable_barcodes(string raw)
    {
        var (value, error) = VariantBarcodeRules.Clean(raw);
        Assert.Null(value);
        Assert.NotNull(error);
        Assert.NotNull(VariantBarcodeRules.Clean(new string('9', 101)).Error);
    }

    // -- With the database -------------------------------------------------------------------
    private sealed class Owner : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "BoutiqueOwner";
    }

    private sealed record World(BoutiqueDbContext Db, TenantContext Tenant, Owner User, Guid ProductId,
        ProductVariant Putty, ProductVariant Primer, Guid Pcs, Guid Box, Guid Tin);

    // Two items of one product: PUTTY-1KG (units PCS base, BOX = 12 PCS; 100 in stock) and PRIMER-1L (no units).
    // TIN exists but is not a unit of either. Rolls back.
    private static async Task WithWorld(Func<World, Task> test)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w7-4-" + tid.ToString("N")[..8]);
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var category = new Category { TenantId = tid, Name = "Paints" };
        var product = new Product
        {
            TenantId = tid, CategoryId = category.Id, Name = "Wall putty", ProductCode = "PUT",
            HsnCode = "3214", GstRate = 18m, IsTaxInclusive = true, IsActive = true,
        };
        var putty = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "PUTTY-1KG", CostPrice = 40m, SellingPrice = 60m, IsActive = true };
        var primer = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "PRIMER-1L", CostPrice = 80m, SellingPrice = 120m, IsActive = true };
        var pcs = new UnitOfMeasure { TenantId = tid, Code = "PCS", Name = "Pieces", DecimalPlaces = 0 };
        var box = new UnitOfMeasure { TenantId = tid, Code = "BOX", Name = "Box", DecimalPlaces = 0 };
        var tin = new UnitOfMeasure { TenantId = tid, Code = "TIN", Name = "Tin", DecimalPlaces = 0 };
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.AddRange(putty, primer);
        db.UnitsOfMeasure.AddRange(pcs, box, tin);
        db.ProductVariantUnits.AddRange(
            new ProductVariantUnit { TenantId = tid, ProductVariantId = putty.Id, UnitOfMeasureId = pcs.Id, Factor = 1m, IsBase = true },
            new ProductVariantUnit { TenantId = tid, ProductVariantId = putty.Id, UnitOfMeasureId = box.Id, Factor = 12m });
        db.InventoryStocks.AddRange(
            new InventoryStock { TenantId = tid, ProductVariantId = putty.Id, QuantityOnHand = 100m, LastUpdatedAt = DateTime.UtcNow },
            new InventoryStock { TenantId = tid, ProductVariantId = primer.Id, QuantityOnHand = 10m, LastUpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        await test(new World(db, tenant, new Owner(), product.Id, putty, primer, pcs.Id, box.Id, tin.Id));
    }

    private static AuditLogService Audit(World w) => new(w.Db, w.Tenant, w.User, new HttpContextAccessor());

    private static Task<BoutiquePOS.Application.Common.Result<List<VariantBarcodeDto>>> Add(World w, ProductVariant v, string barcode, Guid? unitId = null, string? note = null) =>
        new VariantBarcodes_Add_Handler(w.Db, w.Tenant, Audit(w)).Handle(new VariantBarcodes_Add_Command
        {
            ProductId = w.ProductId, VariantId = v.Id, Barcode = barcode, UnitId = unitId, Note = note,
        }, default);

    private static Task<BoutiquePOS.Application.Common.Result<List<VariantBarcodeDto>>> Correct(World w, ProductVariant v, Guid id, string barcode, Guid? unitId = null) =>
        new VariantBarcodes_Update_Handler(w.Db, w.Tenant, Audit(w)).Handle(new VariantBarcodes_Update_Command
        {
            ProductId = w.ProductId, VariantId = v.Id, Id = id, Barcode = barcode, UnitId = unitId,
        }, default);

    private static Task<BoutiquePOS.Application.Common.Result<List<VariantBarcodeDto>>> Remove(World w, ProductVariant v, Guid id) =>
        new VariantBarcodes_Remove_Handler(w.Db, w.Tenant, Audit(w)).Handle(new VariantBarcodes_Remove_Command
        {
            ProductId = w.ProductId, VariantId = v.Id, Id = id,
        }, default);

    private static async Task<List<SearchSellableProducts_Response>> Scan(World w, string code) =>
        (await new SearchSellableProducts_Handler(w.Db, w.Tenant).Handle(new SearchSellableProducts_Query { SearchTerm = code, ExactCode = true }, default)).Data!;

    private static Task<int> AuditCount(World w, Guid variantId) =>
        w.Db.AuditLogs.IgnoreQueryFilters().CountAsync(a => a.TenantId == w.Tenant.TenantId && a.Action == AuditAction.ProductBarcodeChanged && a.EntityId == variantId);

    [PostgreSqlC1Fact]
    public Task A_barcode_added_to_an_existing_item_scans_it_and_is_audited() => WithWorld(async w =>
    {
        Assert.Empty(await Scan(w, "0089012345"));

        var added = await Add(w, w.Putty, " 0089012345 ", note: "maker's new pack");
        Assert.True(added.IsSuccess, added.Error);
        var row = Assert.Single(added.Data!);
        Assert.Equal("0089012345", row.Barcode);         // trimmed, leading zeros kept
        Assert.Null(row.UnitId);
        Assert.Equal(1m, row.Factor);

        var hit = Assert.Single(await Scan(w, "0089012345"));
        Assert.Equal(w.Putty.Id, hit.ProductVariantId);
        Assert.Null(hit.ScannedUnitId);                   // 1 base unit, as for every older barcode

        Assert.Equal(1, await AuditCount(w, w.Putty.Id));
        var audit = await w.Db.AuditLogs.IgnoreQueryFilters().SingleAsync(a => a.TenantId == w.Tenant.TenantId && a.Action == AuditAction.ProductBarcodeChanged);
        Assert.Contains("0089012345", audit.Description);
        Assert.Contains("PUTTY-1KG", audit.Description);

        // The item itself is unchanged: same id, SKU and price.
        var item = await w.Db.ProductVariants.AsNoTracking().SingleAsync(v => v.Id == w.Putty.Id);
        Assert.Equal(("PUTTY-1KG", 60m), (item.Sku, item.SellingPrice));
    });

    [PostgreSqlC1Fact]
    public Task Duplicate_or_ambiguous_barcodes_are_refused() => WithWorld(async w =>
    {
        Assert.True((await Add(w, w.Putty, "ABC123")).IsSuccess);

        Assert.Equal(BarcodeErrors.Duplicate, (await Add(w, w.Primer, "ABC123")).Code);   // another item's barcode
        Assert.Equal(BarcodeErrors.Duplicate, (await Add(w, w.Primer, " abc123 ")).Code); // ignoring case and spaces
        Assert.Equal(BarcodeErrors.Duplicate, (await Add(w, w.Putty, "ABC123")).Code);    // twice on the same item
        Assert.Equal(BarcodeErrors.SkuConflict, (await Add(w, w.Putty, "primer-1l")).Code); // another item's SKU
        Assert.Equal(BarcodeErrors.SkuConflict, (await Add(w, w.Putty, "PUTTY-1KG")).Code); // its own SKU
        Assert.Equal(BarcodeErrors.Invalid, (await Add(w, w.Putty, "12 34")).Code);
        Assert.Equal(BarcodeErrors.Invalid, (await Add(w, w.Putty, "")).Code);

        // Unknown item, or an item of another product id.
        var wrong = await new VariantBarcodes_Add_Handler(w.Db, w.Tenant, Audit(w)).Handle(
            new VariantBarcodes_Add_Command { ProductId = Guid.NewGuid(), VariantId = w.Putty.Id, Barcode = "X1" }, default);
        Assert.Equal(BarcodeErrors.NotFound, wrong.Code);

        // Only the one barcode exists and one audit row; every scan finds exactly one item.
        Assert.Equal(1, await w.Db.ProductVariantBarcodes.CountAsync(b => b.TenantId == w.Tenant.TenantId));
        Assert.Equal(1, await AuditCount(w, w.Putty.Id));
        Assert.Equal(w.Putty.Id, Assert.Single(await Scan(w, "abc123")).ProductVariantId);
        Assert.Equal(w.Primer.Id, Assert.Single(await Scan(w, "PRIMER-1L")).ProductVariantId);
    });

    [PostgreSqlC1Fact]
    public Task A_barcode_in_a_unit_of_the_item_scans_one_of_that_unit() => WithWorld(async w =>
    {
        Assert.Equal(BarcodeErrors.UnitNotSet, (await Add(w, w.Putty, "BOX-PUTTY", w.Tin)).Code);   // not a unit of the item
        Assert.Equal(BarcodeErrors.UnitNotSet, (await Add(w, w.Primer, "BOX-PRIMER", w.Box)).Code); // the other item has no units

        var box = await Add(w, w.Putty, "BOX-PUTTY", w.Box);
        Assert.True(box.IsSuccess, box.Error);
        var row = Assert.Single(box.Data!);
        Assert.Equal(("BOX", 12m), (row.UnitCode, row.Factor));

        var hit = Assert.Single(await Scan(w, "box-putty"));
        Assert.Equal(w.Putty.Id, hit.ProductVariantId);
        Assert.Equal((w.Box, "BOX", 12m), (hit.ScannedUnitId!.Value, hit.ScannedUnitCode, hit.ScannedUnitFactor!.Value));

        // The base unit chosen is the same as no unit.
        var pcs = await Add(w, w.Putty, "PCS-PUTTY", w.Pcs);
        Assert.Null(pcs.Data!.Single(b => b.Barcode == "PCS-PUTTY").UnitId);
        Assert.Null(Assert.Single(await Scan(w, "PCS-PUTTY")).ScannedUnitId);

        // The unit cannot be removed while a barcode sells in it.
        var units = await new VariantUnits_Get_Handler(w.Db, w.Tenant).Handle(new VariantUnits_Get_Query { ProductId = w.ProductId, VariantId = w.Putty.Id }, default);
        var boxRow = units.Data!.Single(u => u.Code == "BOX");
        var removeUnit = new VariantUnits_Remove_Handler(w.Db, w.Tenant);
        var refused = await removeUnit.Handle(new VariantUnits_Remove_Command { ProductId = w.ProductId, VariantId = w.Putty.Id, Id = boxRow.Id }, default);
        Assert.Equal("UNIT_USED_BY_BARCODE", refused.Code);

        // A unit that was switched off never lets the box barcode add the item in the wrong unit.
        var unit = await w.Db.UnitsOfMeasure.SingleAsync(u => u.Id == w.Box);
        unit.IsActive = false;
        await w.Db.SaveChangesAsync();
        Assert.Empty(await Scan(w, "BOX-PUTTY"));
        unit.IsActive = true;
        await w.Db.SaveChangesAsync();

        // After the barcode is removed the unit can go.
        Assert.True((await Remove(w, w.Putty, row.Id)).IsSuccess);
        Assert.True((await removeUnit.Handle(new VariantUnits_Remove_Command { ProductId = w.ProductId, VariantId = w.Putty.Id, Id = boxRow.Id }, default)).IsSuccess);
    });

    [PostgreSqlC1Fact]
    public Task Scan_bill_correct_and_remove_keep_saved_bills_and_stock_right() => WithWorld(async w =>
    {
        var wrong = Assert.Single((await Add(w, w.Putty, "BX-WRONG", w.Box)).Data!);

        // A cashier scans the box barcode and sells 1 BOX: 12 PCS leave stock; the line keeps BOX.
        var hit = Assert.Single(await Scan(w, "BX-WRONG"));
        var sales = new CompleteSale_Handler(w.Db, w.Tenant, w.User, new InvoiceNumberGenerator(w.Db, w.Tenant), Audit(w), new StoreCreditService(w.Db));
        await TestShifts.EnsureOpenAsync(w.Db, w.Tenant.TenantId, w.User.UserId);
        var sale = await sales.Handle(new CompleteSale_Command
        {
            Items = new List<CompleteSaleLineInput>
            {
                new() { ProductVariantId = hit.ProductVariantId, Quantity = hit.ScannedUnitFactor!.Value, UnitId = hit.ScannedUnitId, EnteredQuantity = 1m },
            },
            Payments = new List<CompleteSalePaymentInput> { new() { PaymentMode = PaymentMode.Cash, Amount = 720m, CashReceived = 720m } },
        }, default);
        Assert.True(sale.IsSuccess, sale.Error);
        Assert.Equal(720m, sale.Data!.GrandTotal);                 // 12 PCS x 60, tax included
        w.Db.ChangeTracker.Clear();
        Assert.Equal(88m, (await w.Db.InventoryStocks.AsNoTracking().SingleAsync(s => s.ProductVariantId == w.Putty.Id)).QuantityOnHand);

        // The barcode was printed wrong: correct it. The old value no longer scans; the new one does.
        var corrected = await Correct(w, w.Putty, wrong.Id, "BX-RIGHT", w.Box);
        Assert.True(corrected.IsSuccess, corrected.Error);
        Assert.Equal("BX-RIGHT", Assert.Single(corrected.Data!).Barcode);
        Assert.Empty(await Scan(w, "BX-WRONG"));
        Assert.Equal(w.Putty.Id, Assert.Single(await Scan(w, "BX-RIGHT")).ProductVariantId);

        // Correcting to another item's SKU or a barcode in use is refused.
        Assert.True((await Add(w, w.Primer, "PR-111")).IsSuccess);
        Assert.Equal(BarcodeErrors.Duplicate, (await Correct(w, w.Putty, wrong.Id, "pr-111", w.Box)).Code);
        Assert.Equal(BarcodeErrors.SkuConflict, (await Correct(w, w.Putty, wrong.Id, "PRIMER-1L", w.Box)).Code);

        // Remove it: the item no longer scans by it; the saved bill is exactly as it was.
        Assert.True((await Remove(w, w.Putty, wrong.Id)).IsSuccess);
        Assert.Empty(await Scan(w, "BX-RIGHT"));
        var line = await w.Db.SaleItems.AsNoTracking().SingleAsync(i => i.SaleId == sale.Data!.SaleId);
        Assert.Equal((w.Putty.Id, 12m, "BOX", 1m), (line.ProductVariantId, line.Quantity, line.EnteredUnitCode!, line.EnteredQuantity!.Value));
        Assert.Equal(720m, (await w.Db.Sales.AsNoTracking().SingleAsync(s => s.Id == sale.Data!.SaleId)).GrandTotal);
        Assert.Equal(88m, (await w.Db.InventoryStocks.AsNoTracking().SingleAsync(s => s.ProductVariantId == w.Putty.Id)).QuantityOnHand);

        // Audit: added, corrected, removed on the putty; added on the primer.
        Assert.Equal(3, await AuditCount(w, w.Putty.Id));
        var texts = await w.Db.AuditLogs.IgnoreQueryFilters()
            .Where(a => a.TenantId == w.Tenant.TenantId && a.Action == AuditAction.ProductBarcodeChanged && a.EntityId == w.Putty.Id)
            .Select(a => a.Description).ToListAsync();
        Assert.Contains(texts, t => t.Contains("corrected from BX-WRONG (1 BOX) to BX-RIGHT (1 BOX)"));
        Assert.Contains(texts, t => t.Contains("BX-RIGHT (1 BOX) removed"));
    });

    [PostgreSqlC1Fact]
    public async Task Barcodes_belong_to_one_business()
    {
        await WithWorld(async w =>
        {
            Assert.True((await Add(w, w.Putty, "SHARED-1")).IsSuccess);
            // Another business may use the same printed code; neither sees the other's item.
            var other = new TenantContext();
            other.SetTenant(Guid.NewGuid(), "w7-4-other");
            var search = await new SearchSellableProducts_Handler(w.Db, other).Handle(new SearchSellableProducts_Query { SearchTerm = "SHARED-1", ExactCode = true }, default);
            Assert.Empty(search.Data!);
            var list = await new VariantBarcodes_Get_Handler(w.Db, other).Handle(new VariantBarcodes_Get_Query { ProductId = w.ProductId, VariantId = w.Putty.Id }, default);
            Assert.Equal(BarcodeErrors.NotFound, list.Code);
        });
    }
}
