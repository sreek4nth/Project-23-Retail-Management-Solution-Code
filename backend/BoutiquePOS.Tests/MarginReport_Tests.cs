
using BoutiquePOS.Application.Features.Reports.Margin;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class MarginReport_Tests
{
    private static (string Cs, string Suffix) GetConfig()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));

        var builder = new NpgsqlConnectionStringBuilder(cs);
        Assert.True(
            string.Equals("boutiquepos_c1", builder.Database, StringComparison.OrdinalIgnoreCase),
            "Integration tests must use boutiquepos_c1.");

        return (cs!, Guid.NewGuid().ToString("N")[..8]);
    }

    private static TenantContext NewTenant(Guid tid, string suffix)
    {
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "c4-margin-" + suffix);
        return tenant;
    }

    private static BoutiqueDbContext NewDb(string cs, Guid tid, string suffix)
    {
        return new BoutiqueDbContext(
            new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options,
            NewTenant(tid, suffix));
    }

    [PostgreSqlC1Fact]
    public async Task GoldenDay_UsesTaxExclusiveRevenueAndOriginalCostSnapshots()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();

        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var businessDate = new DateOnly(2026, 11, 16);
        var saleTime = new DateTime(2026, 11, 16, 6, 0, 0, DateTimeKind.Utc);
        var returnTime = new DateTime(2026, 11, 16, 8, 0, 0, DateTimeKind.Utc);

        var category = new Category
        {
            TenantId = tid,
            Name = "MarginCat-" + suffix
        };

        var product = new Product
        {
            TenantId = tid,
            Name = "MarginProduct-" + suffix,
            ProductCode = "MRG-" + suffix,
            CategoryId = category.Id,
            GstRate = 18m,
            IsTaxInclusive = false,
            IsActive = true
        };

        var variant = new ProductVariant
        {
            TenantId = tid,
            ProductId = product.Id,
            Sku = "MRGSKU-" + suffix,
            CostPrice = 62m,
            SellingPrice = 100m,
            IsActive = true
        };

        var sale = new Sale
        {
            TenantId = tid,
            CashierUserId = Guid.NewGuid(),
            CreatedAt = saleTime,
            SubTotal = 300m,
            TaxableTotal = 300m,
            GstTotal = 54m,
            GrandTotal = 354m
        };

        var saleItem = new SaleItem
        {
            TenantId = tid,
            SaleId = sale.Id,
            ProductVariantId = variant.Id,
            Quantity = 3m,
            UnitPrice = 100m,
            GstRate = 18m,
            TaxInclusiveSnapshot = false,
            TaxableAmount = 300m,
            GstAmount = 54m,
            LineTotal = 354m,
            UnitCostSnapshot = 62m
        };

        sale.Items.Add(saleItem);

        var saleReturn = new SaleReturn
        {
            TenantId = tid,
            OriginalSaleId = sale.Id,
            ReturnDate = returnTime,
            ReturnReason = "Golden Day test",
            ProcessedByUserId = Guid.NewGuid(),
            TotalRefundableAmount = 118m
        };

        saleReturn.Items.Add(new SaleReturnItem
        {
            TenantId = tid,
            SaleReturnId = saleReturn.Id,
            OriginalSaleItemId = saleItem.Id,
            ProductVariantId = variant.Id,
            ReturnQuantity = 1m,
            UnitPrice = 118m,
            LineTotal = 118m,
            UnitCostSnapshot = 62m,
            GstRateSnapshot = 18m,
            GstAmountSnapshot = 18m,
            TaxableAmountSnapshot = 100m,
            TaxInclusiveSnapshot = false
        });

        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.Sales.Add(sale);
        db.SaleReturns.Add(saleReturn);

        await db.SaveChangesAsync();

        var handler = new GetMarginReport_Handler(
            db,
            NewTenant(tid, suffix));

        var result = await handler.Handle(
            new GetMarginReport_Query(businessDate, businessDate),
            CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.NotNull(result.Data);

        Assert.Equal(200m, result.Data.NetTaxableRevenue);
        Assert.Equal(200m, result.Data.KnownCostTaxableRevenue);
        Assert.Equal(124m, result.Data.KnownCostOfGoodsSold);
        Assert.Equal(76m, result.Data.KnownCostMargin);
        Assert.Equal(76m, result.Data.TotalMargin);
        Assert.Equal(0, result.Data.UnknownCostLineCount);
        Assert.Equal(0, result.Data.UnknownTaxableReturnLineCount);
        Assert.Equal(0, result.Data.ExcludedExchangeCount);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task UnknownSaleCost_DoesNotReportCompleteMargin()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();

        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var businessDate = new DateOnly(2026, 11, 16);

        var category = new Category
        {
            TenantId = tid,
            Name = "UnknownCostCat-" + suffix
        };

        var product = new Product
        {
            TenantId = tid,
            Name = "UnknownCostProduct-" + suffix,
            ProductCode = "UNC-" + suffix,
            CategoryId = category.Id,
            GstRate = 18m,
            IsTaxInclusive = false,
            IsActive = true
        };

        var variant = new ProductVariant
        {
            TenantId = tid,
            ProductId = product.Id,
            Sku = "UNCSKU-" + suffix,
            CostPrice = 62m,
            SellingPrice = 100m,
            IsActive = true
        };

        var sale = new Sale
        {
            TenantId = tid,
            CashierUserId = Guid.NewGuid(),
            CreatedAt = new DateTime(2026, 11, 16, 6, 0, 0, DateTimeKind.Utc),
            SubTotal = 100m,
            TaxableTotal = 100m,
            GstTotal = 18m,
            GrandTotal = 118m
        };

        sale.Items.Add(new SaleItem
        {
            TenantId = tid,
            SaleId = sale.Id,
            ProductVariantId = variant.Id,
            Quantity = 1m,
            UnitPrice = 100m,
            GstRate = 18m,
            TaxInclusiveSnapshot = false,
            TaxableAmount = 100m,
            GstAmount = 18m,
            LineTotal = 118m,
            UnitCostSnapshot = null
        });

        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.Sales.Add(sale);

        await db.SaveChangesAsync();

        var handler = new GetMarginReport_Handler(
            db,
            NewTenant(tid, suffix));

        var result = await handler.Handle(
            new GetMarginReport_Query(businessDate, businessDate),
            CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.NotNull(result.Data);

        Assert.Equal(100m, result.Data.NetTaxableRevenue);
        Assert.Equal(0m, result.Data.KnownCostTaxableRevenue);
        Assert.Equal(0m, result.Data.KnownCostOfGoodsSold);
        Assert.Equal(0m, result.Data.KnownCostMargin);
        Assert.Null(result.Data.TotalMargin);
        Assert.Equal(1, result.Data.UnknownCostLineCount);
        Assert.Equal(0, result.Data.UnknownTaxableReturnLineCount);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task UnknownReturnTaxableSnapshot_DoesNotReportCompleteRevenueOrMargin()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();

        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var businessDate = new DateOnly(2026, 11, 16);

        var category = new Category
        {
            TenantId = tid,
            Name = "UnknownReturnCat-" + suffix
        };

        var product = new Product
        {
            TenantId = tid,
            Name = "UnknownReturnProduct-" + suffix,
            ProductCode = "URT-" + suffix,
            CategoryId = category.Id,
            GstRate = 18m,
            IsTaxInclusive = false,
            IsActive = true
        };

        var variant = new ProductVariant
        {
            TenantId = tid,
            ProductId = product.Id,
            Sku = "URTSKU-" + suffix,
            CostPrice = 62m,
            SellingPrice = 100m,
            IsActive = true
        };

        var sale = new Sale
        {
            TenantId = tid,
            CashierUserId = Guid.NewGuid(),
            CreatedAt = new DateTime(2026, 11, 16, 6, 0, 0, DateTimeKind.Utc),
            SubTotal = 100m,
            TaxableTotal = 100m,
            GstTotal = 18m,
            GrandTotal = 118m
        };

        var saleItem = new SaleItem
        {
            TenantId = tid,
            SaleId = sale.Id,
            ProductVariantId = variant.Id,
            Quantity = 1m,
            UnitPrice = 100m,
            GstRate = 18m,
            TaxInclusiveSnapshot = false,
            TaxableAmount = 100m,
            GstAmount = 18m,
            LineTotal = 118m,
            UnitCostSnapshot = 62m
        };

        sale.Items.Add(saleItem);

        var saleReturn = new SaleReturn
        {
            TenantId = tid,
            OriginalSaleId = sale.Id,
            ReturnDate = new DateTime(2026, 11, 16, 8, 0, 0, DateTimeKind.Utc),
            ReturnReason = "Unknown taxable snapshot test",
            ProcessedByUserId = Guid.NewGuid(),
            TotalRefundableAmount = 118m
        };

        saleReturn.Items.Add(new SaleReturnItem
        {
            TenantId = tid,
            SaleReturnId = saleReturn.Id,
            OriginalSaleItemId = saleItem.Id,
            ProductVariantId = variant.Id,
            ReturnQuantity = 1m,
            UnitPrice = 118m,
            LineTotal = 118m,
            UnitCostSnapshot = 62m,
            GstRateSnapshot = 18m,
            GstAmountSnapshot = 18m,
            TaxableAmountSnapshot = null,
            TaxInclusiveSnapshot = false
        });

        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.Sales.Add(sale);
        db.SaleReturns.Add(saleReturn);

        await db.SaveChangesAsync();

        var handler = new GetMarginReport_Handler(
            db,
            NewTenant(tid, suffix));

        var result = await handler.Handle(
            new GetMarginReport_Query(businessDate, businessDate),
            CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.NotNull(result.Data);

        Assert.Null(result.Data.NetTaxableRevenue);
        Assert.Equal(1, result.Data.UnknownTaxableReturnLineCount);
        Assert.Equal(0, result.Data.UnknownCostLineCount);
        Assert.Null(result.Data.TotalMargin);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Report_ExcludesAnotherTenantsSales()
    {
        var (cs, suffix) = GetConfig();
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();

        await using var db = NewDb(cs, tenantA, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var businessDate = new DateOnly(2026, 11, 16);
        var saleTime = new DateTime(2026, 11, 16, 6, 0, 0, DateTimeKind.Utc);

        Category CreateCategory(Guid tenantId, string label) => new()
        {
            TenantId = tenantId,
            Name = "MarginTenantCat-" + suffix + label
        };

        var categoryA = CreateCategory(tenantA, "A");
        var categoryB = CreateCategory(tenantB, "B");

        var productA = new Product
        {
            TenantId = tenantA,
            Name = "MarginTenantProduct-A-" + suffix,
            ProductCode = "MRGTA-" + suffix,
            CategoryId = categoryA.Id,
            GstRate = 18m,
            IsTaxInclusive = false,
            IsActive = true
        };

        var productB = new Product
        {
            TenantId = tenantB,
            Name = "MarginTenantProduct-B-" + suffix,
            ProductCode = "MRGTB-" + suffix,
            CategoryId = categoryB.Id,
            GstRate = 18m,
            IsTaxInclusive = false,
            IsActive = true
        };

        var variantA = new ProductVariant
        {
            TenantId = tenantA,
            ProductId = productA.Id,
            Sku = "MRGTAS-" + suffix,
            CostPrice = 60m,
            SellingPrice = 100m,
            IsActive = true
        };

        var variantB = new ProductVariant
        {
            TenantId = tenantB,
            ProductId = productB.Id,
            Sku = "MRGTBS-" + suffix,
            CostPrice = 70m,
            SellingPrice = 200m,
            IsActive = true
        };

        var saleA = new Sale
        {
            TenantId = tenantA,
            CashierUserId = Guid.NewGuid(),
            CreatedAt = saleTime,
            SubTotal = 100m,
            TaxableTotal = 100m,
            GstTotal = 18m,
            GrandTotal = 118m
        };

        saleA.Items.Add(new SaleItem
        {
            TenantId = tenantA,
            SaleId = saleA.Id,
            ProductVariantId = variantA.Id,
            Quantity = 1m,
            UnitPrice = 100m,
            GstRate = 18m,
            TaxInclusiveSnapshot = false,
            TaxableAmount = 100m,
            GstAmount = 18m,
            LineTotal = 118m,
            UnitCostSnapshot = 60m
        });

        var saleB = new Sale
        {
            TenantId = tenantB,
            CashierUserId = Guid.NewGuid(),
            CreatedAt = saleTime,
            SubTotal = 200m,
            TaxableTotal = 200m,
            GstTotal = 36m,
            GrandTotal = 236m
        };

        saleB.Items.Add(new SaleItem
        {
            TenantId = tenantB,
            SaleId = saleB.Id,
            ProductVariantId = variantB.Id,
            Quantity = 1m,
            UnitPrice = 200m,
            GstRate = 18m,
            TaxInclusiveSnapshot = false,
            TaxableAmount = 200m,
            GstAmount = 36m,
            LineTotal = 236m,
            UnitCostSnapshot = 70m
        });

        db.Categories.AddRange(categoryA, categoryB);
        db.Products.AddRange(productA, productB);
        db.ProductVariants.AddRange(variantA, variantB);
        db.Sales.AddRange(saleA, saleB);

        await db.SaveChangesAsync();

        var handler = new GetMarginReport_Handler(
            db,
            NewTenant(tenantA, suffix));

        var result = await handler.Handle(
            new GetMarginReport_Query(businessDate, businessDate),
            CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.NotNull(result.Data);

        Assert.Equal(100m, result.Data.NetTaxableRevenue);
        Assert.Equal(100m, result.Data.KnownCostTaxableRevenue);
        Assert.Equal(60m, result.Data.KnownCostOfGoodsSold);
        Assert.Equal(40m, result.Data.TotalMargin);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Exchange_IsExcludedAndPreventsCompleteMargin()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();

        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var businessDate = new DateOnly(2026, 11, 16);

        var category = new Category
        {
            TenantId = tid,
            Name = "ExchangeCat-" + suffix
        };

        var product = new Product
        {
            TenantId = tid,
            Name = "ExchangeProduct-" + suffix,
            ProductCode = "EXC-" + suffix,
            CategoryId = category.Id,
            GstRate = 18m,
            IsTaxInclusive = false,
            IsActive = true
        };

        var variant = new ProductVariant
        {
            TenantId = tid,
            ProductId = product.Id,
            Sku = "EXCSKU-" + suffix,
            CostPrice = 62m,
            SellingPrice = 100m,
            IsActive = true
        };

        var sale = new Sale
        {
            TenantId = tid,
            CashierUserId = Guid.NewGuid(),
            CreatedAt = new DateTime(2026, 11, 16, 6, 0, 0, DateTimeKind.Utc),
            SubTotal = 100m,
            TaxableTotal = 100m,
            GstTotal = 18m,
            GrandTotal = 118m
        };

        var saleItem = new SaleItem
        {
            TenantId = tid,
            SaleId = sale.Id,
            ProductVariantId = variant.Id,
            Quantity = 1m,
            UnitPrice = 100m,
            GstRate = 18m,
            TaxInclusiveSnapshot = false,
            TaxableAmount = 100m,
            GstAmount = 18m,
            LineTotal = 118m,
            UnitCostSnapshot = 62m
        };

        sale.Items.Add(saleItem);

        var saleReturn = new SaleReturn
        {
            TenantId = tid,
            OriginalSaleId = sale.Id,
            ReturnDate = new DateTime(2026, 11, 16, 8, 0, 0, DateTimeKind.Utc),
            ReturnReason = "Exchange test",
            ProcessedByUserId = Guid.NewGuid(),
            TotalRefundableAmount = 118m
        };

        saleReturn.Items.Add(new SaleReturnItem
        {
            TenantId = tid,
            SaleReturnId = saleReturn.Id,
            OriginalSaleItemId = saleItem.Id,
            ProductVariantId = variant.Id,
            ReturnQuantity = 1m,
            UnitPrice = 118m,
            LineTotal = 118m,
            UnitCostSnapshot = 62m,
            GstRateSnapshot = 18m,
            GstAmountSnapshot = 18m,
            TaxableAmountSnapshot = 100m,
            TaxInclusiveSnapshot = false
        });

        var exchange = new ExchangeTransaction
        {
            TenantId = tid,
            SaleReturnId = saleReturn.Id,
            ReplacementProductVariantId = variant.Id,
            ReplacementQuantity = 1,
            ReplacementUnitPrice = 100m,
            DifferenceAmount = 0m,
            ProcessedByUserId = Guid.NewGuid()
        };

        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.Sales.Add(sale);
        db.SaleReturns.Add(saleReturn);
        db.ExchangeTransactions.Add(exchange);

        await db.SaveChangesAsync();

        var handler = new GetMarginReport_Handler(
            db,
            NewTenant(tid, suffix));

        var result = await handler.Handle(
            new GetMarginReport_Query(businessDate, businessDate),
            CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.NotNull(result.Data);

        Assert.Equal(1, result.Data.ExcludedExchangeCount);
        Assert.Null(result.Data.NetTaxableRevenue);
        Assert.Equal(100m, result.Data.KnownCostTaxableRevenue);
        Assert.Equal(62m, result.Data.KnownCostOfGoodsSold);
        Assert.Equal(38m, result.Data.KnownCostMargin);
        Assert.Null(result.Data.TotalMargin);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task BusinessDayCutoff_UsesExactFourAmBoundary()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();

        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var businessDate = new DateOnly(2026, 11, 16);

        db.ShopConfigurations.Add(new ShopConfiguration
        {
            TenantId = tid,
            TimezoneId = "Asia/Kolkata",
            BusinessDayCutoffLocal = new TimeSpan(4, 0, 0)
        });

        var category = new Category
        {
            TenantId = tid,
            Name = "CutoffCat-" + suffix
        };

        var product = new Product
        {
            TenantId = tid,
            Name = "CutoffProduct-" + suffix,
            ProductCode = "CUT-" + suffix,
            CategoryId = category.Id,
            GstRate = 18m,
            IsTaxInclusive = false,
            IsActive = true
        };

        var variant = new ProductVariant
        {
            TenantId = tid,
            ProductId = product.Id,
            Sku = "CUTSKU-" + suffix,
            CostPrice = 60m,
            SellingPrice = 100m,
            IsActive = true
        };

        Sale CreateSale(DateTime createdAt, string label)
        {
            var sale = new Sale
            {
                TenantId = tid,
                CashierUserId = Guid.NewGuid(),
                CreatedAt = createdAt,
                SubTotal = 100m,
                TaxableTotal = 100m,
                GstTotal = 18m,
                GrandTotal = 118m
            };

            sale.Items.Add(new SaleItem
            {
                TenantId = tid,
                SaleId = sale.Id,
                ProductVariantId = variant.Id,
                Quantity = 1m,
                UnitPrice = 100m,
                GstRate = 18m,
                TaxInclusiveSnapshot = false,
                TaxableAmount = 100m,
                GstAmount = 18m,
                LineTotal = 118m,
                UnitCostSnapshot = 60m
            });

            return sale;
        }

        // 03:59 IST on Nov 16: belongs to business date Nov 15.
        var beforeCutoff = CreateSale(
            new DateTime(2026, 11, 15, 22, 29, 0, DateTimeKind.Utc),
            "BeforeCutoff");

        // Exactly 04:00 IST on Nov 16: belongs to business date Nov 16.
        var atCutoff = CreateSale(
            new DateTime(2026, 11, 15, 22, 30, 0, DateTimeKind.Utc),
            "AtCutoff");

        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.Sales.AddRange(beforeCutoff, atCutoff);

        await db.SaveChangesAsync();

        var handler = new GetMarginReport_Handler(
            db,
            NewTenant(tid, suffix));

        var result = await handler.Handle(
            new GetMarginReport_Query(businessDate, businessDate),
            CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.NotNull(result.Data);

        Assert.Equal(100m, result.Data.NetTaxableRevenue);
        Assert.Equal(100m, result.Data.KnownCostTaxableRevenue);
        Assert.Equal(60m, result.Data.KnownCostOfGoodsSold);
        Assert.Equal(40m, result.Data.KnownCostMargin);
        Assert.Equal(40m, result.Data.TotalMargin);

        await tx.RollbackAsync();
    }
}

