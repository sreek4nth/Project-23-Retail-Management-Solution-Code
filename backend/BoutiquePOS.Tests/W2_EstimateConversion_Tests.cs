using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Features.Estimates;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Estimates;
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

// W2 slice 6b (NR-09, DEC-02 default; check W2-01): selected estimate lines become invoice lines.
// The bill keeps the estimate's saved price, rate and unit (even after they change), each estimate
// line converts at most once (also when two tills try at the same moment), and the estimate shows
// Partly converted / Converted. Data is committed under a fresh synthetic tenant (two sessions).
public class W2_EstimateConversion_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private sealed record Seeded(TenantContext Tenant, As Owner, As Cashier, Guid EstimateId, Guid TinLineId, Guid BrushLineId,
        Guid EmulsionId, Guid BrushId, Guid TinUnitId);

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    // Estimate: 2 TIN of emulsion (TIN = 20 LTR, 120 per LTR) + 3 brushes at rate 2 (230).
    // Then the prices change: emulsion 130, brush rate 2 = 240, TIN factor 10.
    private static async Task<Seeded> SeedAsync(DbContextOptions<BoutiqueDbContext> options, string label)
    {
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, label + "-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), "BoutiqueOwner");
        var cashier = new As(Guid.NewGuid(), "Cashier");

        await using var db = new BoutiqueDbContext(options, tenant);
        foreach (var (u, role) in new[] { (owner, UserRole.BoutiqueOwner), (cashier, UserRole.Cashier) })
            db.Users.Add(new User { Id = u.UserId, TenantId = tid, Email = $"{role}-{u.UserId:N}@demo.test".ToLowerInvariant(), PasswordHash = "x", FullName = "Demo " + role, Role = role, IsActive = true });
        var category = new Category { TenantId = tid, Name = "Paints" };
        var pEmu = new Product { TenantId = tid, CategoryId = category.Id, Name = "Interior emulsion", ProductCode = "EMU", HsnCode = "3209", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var pBrush = new Product { TenantId = tid, CategoryId = category.Id, Name = "Paint brush 4 inch", ProductCode = "BRUSH", HsnCode = "9603", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var emulsion = new ProductVariant { TenantId = tid, ProductId = pEmu.Id, Sku = "EMU-WHT", CostPrice = 90m, SellingPrice = 120m, IsActive = true };
        var brush = new ProductVariant { TenantId = tid, ProductId = pBrush.Id, Sku = "BRUSH-4", CostPrice = 150m, SellingPrice = 250m, IsActive = true };
        var ltr = new UnitOfMeasure { TenantId = tid, Code = "LTR", Name = "Litre", DecimalPlaces = 2 };
        var tin = new UnitOfMeasure { TenantId = tid, Code = "TIN", Name = "Tin", DecimalPlaces = 0 };
        db.Categories.Add(category);
        db.Products.AddRange(pEmu, pBrush);
        db.ProductVariants.AddRange(emulsion, brush);
        db.UnitsOfMeasure.AddRange(ltr, tin);
        db.ProductVariantUnits.AddRange(
            new ProductVariantUnit { TenantId = tid, ProductVariantId = emulsion.Id, UnitOfMeasureId = ltr.Id, Factor = 1m, IsBase = true },
            new ProductVariantUnit { TenantId = tid, ProductVariantId = emulsion.Id, UnitOfMeasureId = tin.Id, Factor = 20m });
        db.VariantRates.Add(new VariantRate { TenantId = tid, ProductVariantId = brush.Id, Slot = 2, Price = 230m });
        db.InventoryStocks.AddRange(
            new InventoryStock { TenantId = tid, ProductVariantId = emulsion.Id, QuantityOnHand = 100m, LastUpdatedAt = DateTime.UtcNow },
            new InventoryStock { TenantId = tid, ProductVariantId = brush.Id, QuantityOnHand = 10m, LastUpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var saved = await new SaveEstimate_Handler(db, tenant, owner).Handle(new SaveEstimate_Command
        {
            CustomerName = "Demo customer",
            Lines = new List<EstimateLineInput>
            {
                new() { ProductVariantId = emulsion.Id, Quantity = 40m, UnitId = tin.Id, EnteredQuantity = 2m },
                new() { ProductVariantId = brush.Id, Quantity = 3m, RateSlot = 2 },
            },
        }, default);
        Assert.True(saved.IsSuccess, saved.Error);

        // Prices and the unit factor change after the estimate was given.
        db.ChangeTracker.Clear();
        (await db.ProductVariants.SingleAsync(v => v.Id == emulsion.Id)).SellingPrice = 130m;
        (await db.VariantRates.SingleAsync(r => r.ProductVariantId == brush.Id)).Price = 240m;
        (await db.ProductVariantUnits.SingleAsync(u => u.UnitOfMeasureId == tin.Id)).Factor = 10m;
        await db.SaveChangesAsync();

        var lines = saved.Data!.Lines;
        return new Seeded(tenant, owner, cashier, saved.Data.EstimateId,
            lines.Single(l => l.Sku == "EMU-WHT").LineId, lines.Single(l => l.Sku == "BRUSH-4").LineId,
            emulsion.Id, brush.Id, tin.Id);
    }

    private static CompleteSale_Command Bill(Seeded s, string key, params CompleteSaleLineInput[] lines) => new()
    {
        OperationKey = key,
        Items = lines.ToList(),
        Payments = new List<CompleteSalePaymentInput>(),
    };

    private static CompleteSaleLineInput BrushLine(Seeded s, decimal qty = 3m) =>
        new() { ProductVariantId = s.BrushId, Quantity = qty, RateSlot = 2, EstimateLineId = s.BrushLineId };

    private static CompleteSaleLineInput TinLine(Seeded s) =>
        new() { ProductVariantId = s.EmulsionId, Quantity = 40m, UnitId = s.TinUnitId, EnteredQuantity = 2m, EstimateLineId = s.TinLineId };

    private static async Task<Result<CompleteSale_Response>> PostAsync(
        DbContextOptions<BoutiqueDbContext> options, Seeded s, As user, CompleteSale_Command command, decimal amount)
    {
        command.Payments = new List<CompleteSalePaymentInput>
        {
            new() { PaymentMode = PaymentMode.UPI, Amount = amount, ReferenceNumber = "UPI-" + Guid.NewGuid().ToString("N")[..8], Operator = "Demo cashier" },
        };
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        return await new CompleteSale_Handler(db, s.Tenant, user, new InvoiceNumberGenerator(db, s.Tenant),
            new AuditLogService(db, s.Tenant, user, new HttpContextAccessor()), new StoreCreditService(db)).Handle(command, default);
    }

    private static string Key() => "w2-est-" + Guid.NewGuid().ToString("N")[..12];

    [PostgreSqlC1Fact]
    public async Task Selected_lines_bill_at_the_estimate_values_once_each_and_the_estimate_follows()
    {
        var options = Options();
        var s = await SeedAsync(options, "w2-conv");

        // A line that differs from the estimate is refused.
        var changed = await PostAsync(options, s, s.Cashier, Bill(s, Key(), BrushLine(s, 2m)), 460m);
        Assert.Equal("estimate_line_mismatch", changed.Code);

        // A cashier converts the rate-2 brush line: price stays 230 (rate is now 240).
        var first = await PostAsync(options, s, s.Cashier, Bill(s, Key(), BrushLine(s)), 690m);
        Assert.True(first.IsSuccess, first.Error);
        Assert.Equal(690m, first.Data!.GrandTotal);

        // The same line cannot be billed again.
        var again = await PostAsync(options, s, s.Cashier, Bill(s, Key(), BrushLine(s)), 690m);
        Assert.Equal("estimate_line_converted", again.Code);

        await using (var db = new BoutiqueDbContext(options, s.Tenant))
        {
            var est = await new GetEstimate_Handler(db, s.Tenant, s.Owner).Handle(new GetEstimate_Query { EstimateId = s.EstimateId }, default);
            Assert.Equal(EstimateStatus.PartlyConverted, est.Data!.Status);
            Assert.Equal(first.Data.InvoiceNumber, est.Data.Lines.Single(l => l.LineId == s.BrushLineId).ConvertedInvoiceNumber);
            Assert.Null(est.Data.Lines.Single(l => l.LineId == s.TinLineId).ConvertedSaleId);
        }

        // The tin line: 2 TIN of 20 LTR at 120 as estimated (now 130 and TIN = 10 LTR).
        var second = await PostAsync(options, s, s.Owner, Bill(s, Key(), TinLine(s)), 4800m);
        Assert.True(second.IsSuccess, second.Error);
        await using (var db = new BoutiqueDbContext(options, s.Tenant))
        {
            var line = await db.SaleItems.AsNoTracking().SingleAsync(i => i.SaleId == second.Data!.SaleId);
            Assert.Equal((40m, 120m, "TIN", 20m, 2m), (line.Quantity, line.UnitPrice, line.EnteredUnitCode, line.EnteredUnitFactor!.Value, line.EnteredQuantity!.Value));
            var est = await db.Estimates.AsNoTracking().SingleAsync(e => e.Id == s.EstimateId);
            Assert.Equal(EstimateStatus.Converted, est.Status);
            Assert.Equal(2, await db.Sales.CountAsync());
            Assert.Equal(60m, (await db.InventoryStocks.AsNoTracking().SingleAsync(x => x.ProductVariantId == s.EmulsionId)).QuantityOnHand);
        }

        // A converted estimate cannot be edited; it can be copied.
        await using (var db = new BoutiqueDbContext(options, s.Tenant))
        {
            var edit = await new SaveEstimate_Handler(db, s.Tenant, s.Owner).Handle(new SaveEstimate_Command
            {
                EstimateId = s.EstimateId, ExpectedVersion = 3,
                Lines = new List<EstimateLineInput> { new() { ProductVariantId = s.BrushId, Quantity = 1m } },
            }, default);
            Assert.Equal(EstimateErrors.NotEditable, edit.Code);
        }
    }

    [PostgreSqlC1Fact]
    public async Task Two_tills_converting_the_same_line_at_once_post_one_invoice()
    {
        var options = Options();
        var s = await SeedAsync(options, "w2-conv-race");

        var results = await Task.WhenAll(
            PostAsync(options, s, s.Owner, Bill(s, Key(), BrushLine(s)), 690m),
            PostAsync(options, s, s.Cashier, Bill(s, Key(), BrushLine(s)), 690m));

        Assert.Equal(1, results.Count(r => r.IsSuccess));
        Assert.Equal("estimate_line_converted", results.Single(r => !r.IsSuccess).Code);
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        Assert.Equal(1, await db.Sales.CountAsync());
        Assert.Equal(7m, (await db.InventoryStocks.AsNoTracking().SingleAsync(x => x.ProductVariantId == s.BrushId)).QuantityOnHand);
    }
}
