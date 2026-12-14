using BoutiquePOS.Application.Common.Export;
using BoutiquePOS.Application.Features.Reports.Tax;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Identity;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class TaxHsnReport_Tests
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

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var opts = new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(ConnectionString).Options;
        return new BoutiqueDbContext(opts, new TestTenantContext { TenantId = tenantId });
    }

    private static async Task<(Guid cashierId, Guid variantId)> SeedBase(BoutiqueDbContext db, Guid tid)
    {
        var user = new User
        {
            TenantId = tid, Email = "c-" + Guid.NewGuid().ToString("N") + "@example.com",
            PasswordHash = "x", FullName = "Cashier", Role = UserRole.Cashier,
            IsActive = true, CreatedAt = DateTime.UtcNow,
        };
        db.Users.Add(user);
        var cat = new Category { TenantId = tid, Name = "Cat-" + Guid.NewGuid().ToString("N")[..6], IsActive = true };
        db.Categories.Add(cat);
        await db.SaveChangesAsync();
        var prod = new Product
        {
            TenantId = tid, Name = "Widget", ProductCode = "PC-" + Guid.NewGuid().ToString("N")[..6],
            CategoryId = cat.Id, GstRate = 18m, IsTaxInclusive = false, IsActive = true,
        };
        db.Products.Add(prod);
        await db.SaveChangesAsync();
        var variant = new ProductVariant
        {
            TenantId = tid, ProductId = prod.Id, Sku = "SKU-" + Guid.NewGuid().ToString("N")[..8],
            CostPrice = 50m, SellingPrice = 100m, IsActive = true,
        };
        db.ProductVariants.Add(variant);
        await db.SaveChangesAsync();
        return (user.Id, variant.Id);
    }

    private static async Task AddSale(BoutiqueDbContext db, Guid tid, Guid cashier, Guid variant,
        DateTime createdAtUtc, string? hsn, decimal rate, decimal qty, decimal taxable, decimal gst)
    {
        var sale = new Sale
        {
            TenantId = tid, CashierUserId = cashier, CreatedAt = createdAtUtc,
            TaxableTotal = taxable, GstTotal = gst, GrandTotal = taxable + gst,
        };
        sale.Items.Add(new SaleItem
        {
            TenantId = tid, ProductVariantId = variant, Quantity = qty, UnitPrice = taxable / qty,
            GstRate = rate, TaxableAmount = taxable, GstAmount = gst, LineTotal = taxable + gst,
            HsnCodeSnapshot = hsn, CreatedAt = createdAtUtc,
        });
        db.Sales.Add(sale);
        await db.SaveChangesAsync();
    }

    private static Task<BoutiquePOS.Application.Common.Result<TaxHsnReportResponse>> Run(
        BoutiqueDbContext db, Guid tid, DateOnly from, DateOnly to)
        => new GetTaxHsnReport_Handler(db, new TestTenantContext { TenantId = tid })
            .Handle(new GetTaxHsnReport_Query(from, to), CancellationToken.None);

    [Fact]
    public async Task LeadingZeroHsn_IsPreservedAsString()
    {
        var tid = Guid.NewGuid();
        using var db = NewDb(tid);
        var (cashier, variant) = await SeedBase(db, tid);
        var at = new DateTime(2026, 11, 17, 6, 0, 0, DateTimeKind.Utc);
        await AddSale(db, tid, cashier, variant, at, "0910", 18m, 1m, 100m, 18m);

        var r = await Run(db, tid, new DateOnly(2026, 11, 17), new DateOnly(2026, 11, 17));

        Assert.True(r.IsSuccess);
        Assert.Equal("0910", Assert.Single(r.Data!.Rows).HsnCode);
    }

    [Fact]
    public async Task Rows_GroupByHsnAndRate_AndTotalsMatch()
    {
        var tid = Guid.NewGuid();
        using var db = NewDb(tid);
        var (cashier, variant) = await SeedBase(db, tid);
        var at = new DateTime(2026, 11, 17, 6, 0, 0, DateTimeKind.Utc);
        await AddSale(db, tid, cashier, variant, at, "6109", 18m, 1m, 100m, 18m);
        await AddSale(db, tid, cashier, variant, at, "6109", 18m, 2m, 200m, 36m);
        await AddSale(db, tid, cashier, variant, at, "6109", 5m, 1m, 100m, 5m);

        var r = await Run(db, tid, new DateOnly(2026, 11, 17), new DateOnly(2026, 11, 17));

        Assert.Equal(2, r.Data!.Rows.Count);
        var r18 = r.Data.Rows.Single(x => x.GstRate == 18m);
        Assert.Equal(3m, r18.Quantity);
        Assert.Equal(300m, r18.TaxableAmount);
        Assert.Equal(54m, r18.GstAmount);
        Assert.Equal(400m, r.Data.TotalTaxableAmount);
        Assert.Equal(59m, r.Data.TotalGstAmount);
    }

    [Fact]
    public async Task SaleBeforeCutoff_BelongsToPreviousBusinessDay()
    {
        var tid = Guid.NewGuid();
        using var db = NewDb(tid);
        var (cashier, variant) = await SeedBase(db, tid);
        // 02:00 IST on 17 Nov = 20:30 UTC on 16 Nov -> business date 16 Nov (04:00 cutoff)
        var early = new DateTime(2026, 11, 16, 20, 30, 0, DateTimeKind.Utc);
        await AddSale(db, tid, cashier, variant, early, "6109", 18m, 1m, 100m, 18m);

        var on17 = await Run(db, tid, new DateOnly(2026, 11, 17), new DateOnly(2026, 11, 17));
        var on16 = await Run(db, tid, new DateOnly(2026, 11, 16), new DateOnly(2026, 11, 16));

        Assert.Empty(on17.Data!.Rows);
        Assert.Single(on16.Data!.Rows);
    }

    [Fact]
    public void Csv_ForcesTextOnHsn_AndNeutralizesFormulaText()
    {
        var headers = new[] { "HsnCode", "Name" };
        var rows = new List<IEnumerable<string?>>
        {
            new string?[] { "0910", "=cmd|calc" },
        };

        var csv = CsvExporter.BuildCsv(headers, rows, new HashSet<int> { 0 });

        Assert.DoesNotContain(Environment.NewLine + "0910", csv);
        Assert.DoesNotContain("," + "=cmd", csv);
        Assert.Contains("0910", csv);
        Assert.Contains("=cmd|calc", csv);
    }

    // C4 final run (B.12): ADR-006 D3 - sale returns are netted by their own
    // business date (Golden Day: GST after return = 54 - 18 = 36); a return line
    // without tax snapshots is counted, not estimated.
    [Fact]
    public async Task Returns_AreNettedByReturnBusinessDate_UnknownSnapshotsCounted()
    {
        var tid = Guid.NewGuid();
        using var db = NewDb(tid);
        var (cashier, variant) = await SeedBase(db, tid);
        var at = new DateTime(2026, 11, 17, 6, 0, 0, DateTimeKind.Utc);
        var sale = new Sale
        {
            TenantId = tid, CashierUserId = cashier, CreatedAt = at,
            TaxableTotal = 300m, GstTotal = 54m, GrandTotal = 354m,
        };
        var item = new SaleItem
        {
            TenantId = tid, ProductVariantId = variant, Quantity = 3m, UnitPrice = 100m,
            GstRate = 18m, TaxableAmount = 300m, GstAmount = 54m, LineTotal = 354m,
            HsnCodeSnapshot = "6109", CreatedAt = at,
        };
        sale.Items.Add(item);
        db.Sales.Add(sale);
        await db.SaveChangesAsync();

        SaleReturn NewReturn(DateTime when, decimal? taxable, decimal? gst) => new()
        {
            TenantId = tid, OriginalSaleId = sale.Id, ReturnDate = when, ReturnReason = "t",
            Status = ReturnStatus.Completed, TotalRefundableAmount = 118m, ProcessedByUserId = cashier,
            CreatedAt = when,
            Items =
            {
                new SaleReturnItem
                {
                    TenantId = tid, OriginalSaleItemId = item.Id, ProductVariantId = variant,
                    ReturnQuantity = 1m, UnitPrice = 100m, LineTotal = 118m,
                    GstRateSnapshot = 18m, TaxableAmountSnapshot = taxable, GstAmountSnapshot = gst,
                    TaxInclusiveSnapshot = false, CreatedAt = when,
                }
            }
        };
        db.SaleReturns.Add(NewReturn(at.AddHours(2), 100m, 18m));                       // same business day, known
        db.SaleReturns.Add(NewReturn(at.AddHours(3), null, null));                      // same day, no snapshot
        db.SaleReturns.Add(NewReturn(new DateTime(2026, 11, 18, 6, 0, 0, DateTimeKind.Utc), 100m, 18m)); // next day
        await db.SaveChangesAsync();

        var day = await Run(db, tid, new DateOnly(2026, 11, 17), new DateOnly(2026, 11, 17));
        Assert.True(day.IsSuccess, day.Error);
        var row = Assert.Single(day.Data!.Rows);
        Assert.Equal(2m, row.Quantity);
        Assert.Equal(1, row.LineCount);
        Assert.Equal(200m, day.Data.TotalTaxableAmount);
        Assert.Equal(36m, day.Data.TotalGstAmount);
        Assert.Equal(236m, day.Data.TotalLineAmount);
        Assert.Equal(1, day.Data.ReturnLineCount);
        Assert.Equal(1, day.Data.UnknownTaxReturnLineCount);
        Assert.Equal(0, day.Data.ExcludedExchangeCount);

        var nextDay = await Run(db, tid, new DateOnly(2026, 11, 18), new DateOnly(2026, 11, 18));
        Assert.Equal(-100m, nextDay.Data!.TotalTaxableAmount);
        Assert.Equal(-18m, nextDay.Data.TotalGstAmount);
    }
}
