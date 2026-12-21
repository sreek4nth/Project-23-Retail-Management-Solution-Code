using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Features.GstInvoice.Get;
using BoutiquePOS.Application.Features.Returns.ProcessReturn;
using BoutiquePOS.Application.Features.Units;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using BoutiquePOS.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W2 slice 4a (GAP-W1-026): selling in one of the item's units.
// Emulsion kept in LTR (2 decimals); TIN = 20 LTR. 2 TIN is posted as 40 LTR: price, tax and
// stock use the base quantity; the line keeps "2 TIN, factor 20" and the invoice shows it.
public class W2_SaleUnits_Tests
{
    private sealed class Owner : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "BoutiqueOwner";
    }

    [PostgreSqlC1Fact]
    public async Task Sale_in_tins_posts_base_litres_keeps_the_unit_and_refuses_a_wrong_base_quantity()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w2-units-" + tid.ToString("N")[..8]);
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var category = new Category { TenantId = tid, Name = "Paints" };
        var product = new Product
        {
            TenantId = tid, CategoryId = category.Id, Name = "Interior emulsion", ProductCode = "EMU",
            HsnCode = "3209", GstRate = 18m, IsTaxInclusive = true, IsActive = true,
        };
        var variant = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "EMU-WHT", CostPrice = 90m, SellingPrice = 120m, IsActive = true };
        var ltr = new UnitOfMeasure { TenantId = tid, Code = "LTR", Name = "Litre", DecimalPlaces = 2 };
        var tin = new UnitOfMeasure { TenantId = tid, Code = "TIN", Name = "Tin", DecimalPlaces = 0 };
        var box = new UnitOfMeasure { TenantId = tid, Code = "BOX", Name = "Box", DecimalPlaces = 0 }; // not set on the item
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.UnitsOfMeasure.AddRange(ltr, tin, box);
        db.ProductVariantUnits.AddRange(
            new ProductVariantUnit { TenantId = tid, ProductVariantId = variant.Id, UnitOfMeasureId = ltr.Id, Factor = 1m, IsBase = true },
            new ProductVariantUnit { TenantId = tid, ProductVariantId = variant.Id, UnitOfMeasureId = tin.Id, Factor = 20m });
        db.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = variant.Id, QuantityOnHand = 100m, LastUpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var user = new Owner();
        var handler = new CompleteSale_Handler(db, tenant, user, new InvoiceNumberGenerator(db, tenant),
            new AuditLogService(db, tenant, user, new HttpContextAccessor()), new StoreCreditService(db));
        CompleteSale_Command Sell(Guid? unitId, decimal entered, decimal baseQty) => new()
        {
            Items = new List<CompleteSaleLineInput>
            {
                new() { ProductVariantId = variant.Id, Quantity = baseQty, UnitId = unitId, EnteredQuantity = entered },
            },
            Payments = new List<CompleteSalePaymentInput>
            {
                new() { PaymentMode = PaymentMode.UPI, Amount = baseQty * 120m, ReferenceNumber = "UPI-TIN", Operator = "Demo cashier" },
            },
        };

        // The base quantity must match the unit: 2 TIN is 40 LTR, not 39.
        var mismatch = await handler.Handle(Sell(tin.Id, 2m, 39m), default);
        Assert.Equal("unit_quantity_mismatch", mismatch.Code);
        // A unit that is not set on the item is refused.
        var notSet = await handler.Handle(Sell(box.Id, 1m, 1m), default);
        Assert.Equal("invalid_unit", notSet.Code);
        // TIN allows whole tins only.
        var part = await handler.Handle(Sell(tin.Id, 1.5m, 30m), default);
        Assert.Equal("invalid_unit", part.Code);
        // W2 slice 5: a line in the base unit must fit its decimals (LTR allows 2).
        var tooFine = await handler.Handle(Sell(null, 0m, 1.255m), default);
        Assert.Equal("invalid_quantity", tooFine.Code);
        Assert.Equal(0, await db.Sales.CountAsync());

        var sale = await handler.Handle(Sell(tin.Id, 2m, 40m), default);
        Assert.True(sale.IsSuccess, sale.Error);
        Assert.Equal(4800m, sale.Data!.GrandTotal);          // 40 LTR x 120, tax included
        Assert.Equal("TIN", sale.Data!.Items.Single().EnteredUnitCode);

        var line = await db.SaleItems.AsNoTracking().SingleAsync(i => i.SaleId == sale.Data!.SaleId);
        Assert.Equal(40m, line.Quantity);
        Assert.Equal(120m, line.UnitPrice);                  // price stays per LTR
        Assert.Equal("TIN", line.EnteredUnitCode);
        Assert.Equal(20m, line.EnteredUnitFactor);
        Assert.Equal(2m, line.EnteredQuantity);

        db.ChangeTracker.Clear();
        var stock = await db.InventoryStocks.AsNoTracking().SingleAsync(s => s.ProductVariantId == variant.Id);
        Assert.Equal(60m, stock.QuantityOnHand);             // 100 - 40 LTR

        var invoice = await new GetGstInvoice_Handler(db, tenant).Handle(new GetGstInvoice_Query { SaleId = sale.Data!.SaleId }, default);
        Assert.True(invoice.IsSuccess, invoice.Error);
        var invLine = invoice.Data!.Items.Single();
        Assert.Equal(40m, invLine.Quantity);
        Assert.Equal("TIN", invLine.EnteredUnitCode);
        Assert.Equal(2m, invLine.EnteredQuantity);

        // A later factor change does not change the posted line.
        var tinRow = await db.ProductVariantUnits.SingleAsync(u => u.UnitOfMeasureId == tin.Id);
        tinRow.Factor = 10m;
        await db.SaveChangesAsync();
        Assert.Equal(20m, (await db.SaleItems.AsNoTracking().SingleAsync(i => i.SaleId == sale.Data!.SaleId)).EnteredUnitFactor);

        // W2 slice 4b: a return of 20 LTR from the "2 TIN" line is saved as 1 TIN, using the factor
        // saved on the sale line (20), not today's factor (10). 5 LTR more stays in LTR only.
        var returns = new ProcessReturn_Handler(db, tenant, user);
        ProcessReturn_Command Return(decimal litres) => new()
        {
            OriginalSaleId = sale.Data!.SaleId, ReturnReason = "Unopened tin",
            Items = new List<ReturnItemInput> { new() { SaleItemId = line.Id, ReturnQuantity = litres } },
        };
        var oneTin = await returns.Handle(Return(20m), default);
        Assert.True(oneTin.IsSuccess, oneTin.Error);
        var loose = await returns.Handle(Return(5m), default);
        Assert.True(loose.IsSuccess, loose.Error);
        var returned = await db.SaleReturnItems.AsNoTracking().Where(r => r.OriginalSaleItemId == line.Id).ToListAsync();
        var tinReturn = returned.Single(r => r.ReturnQuantity == 20m);
        Assert.Equal("TIN", tinReturn.EnteredUnitCode);
        Assert.Equal(20m, tinReturn.EnteredUnitFactor);
        Assert.Equal(1m, tinReturn.EnteredQuantity);
        Assert.Null(returned.Single(r => r.ReturnQuantity == 5m).EnteredUnitCode);
    }

    [Fact]
    public void Later_line_keeps_the_original_unit_only_for_whole_units()
    {
        // Used for returns (sale line unit) and goods receipts (PO line unit).
        var box = LineUnits.FromOriginal("BOX", 12m, 24m);
        Assert.Equal(new LineUnitSnapshot("BOX", 12m, 2m), box);
        Assert.Null(LineUnits.FromOriginal("BOX", 12m, 18m));   // 1.5 BOX: base unit only
        Assert.Null(LineUnits.FromOriginal(null, null, 24m));    // ordered in the base unit
        Assert.Null(LineUnits.FromOriginal("BOX", 12m, 0m));
    }
}
