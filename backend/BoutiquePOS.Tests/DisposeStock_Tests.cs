using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.DamagedStock;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BoutiquePOS.Tests;

public class DisposeStock_Tests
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

    private class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; set; }
        public Guid TenantId { get; set; }
        public string Email => "test@test";
        public string Role => "BoutiqueOwner";
    }

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var opts = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        return new BoutiqueDbContext(opts, new TestTenantContext { TenantId = tenantId });
    }

    private static async Task<Guid> SeedStock(
        BoutiqueDbContext db, Guid tenantId, decimal qty = 10m, decimal cost = 60m,
        decimal damagedQty = 0m, decimal quarantinedQty = 0m)
    {
        var category = new Category
        {
            TenantId = tenantId, Name = "Cat", IsActive = true, CreatedAt = DateTime.UtcNow,
        };
        db.Categories.Add(category);

        var product = new Product
        {
            TenantId = tenantId, Name = "Prod",
            ProductCode = "P-" + Guid.NewGuid().ToString("N").Substring(0, 6),
            CategoryId = category.Id, IsActive = true, CreatedAt = DateTime.UtcNow,
        };
        db.Products.Add(product);

        var variant = new ProductVariant
        {
            TenantId = tenantId, ProductId = product.Id,
            Sku = "SKU-" + Guid.NewGuid().ToString("N").Substring(0, 8),
            SellingPrice = 100m, CostPrice = cost, CreatedAt = DateTime.UtcNow,
        };
        db.ProductVariants.Add(variant);

        var stock = new InventoryStock
        {
            TenantId = tenantId, ProductVariantId = variant.Id,
            QuantityOnHand = qty,
            AverageCost = cost,
            TotalCostValue = qty * cost,
            DamagedQuantity = damagedQty,
            DamagedCostValue = damagedQty > 0 ? damagedQty * cost : null,
            QuarantinedQuantity = quarantinedQty,
            QuarantinedCostValue = quarantinedQty > 0 ? quarantinedQty * cost : null,
            LastUpdatedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow,
        };
        db.InventoryStocks.Add(stock);
        await db.SaveChangesAsync();
        return variant.Id;
    }

    private static async Task<Guid> SeedApprovalToken(
        BoutiqueDbContext db, Guid tenantId, ApprovalPurpose purpose,
        Guid productVariantId, decimal quantity, StockDisposition from, StockDisposition to, string reason)
    {
        var token = new ApprovalToken
        {
            TenantId = tenantId,
            CashierUserId = Guid.NewGuid(),
            ManagerUserId = Guid.NewGuid(),
            Purpose = purpose,
            ReferenceEntityType = "InventoryStock",
            IssuedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddSeconds(60),
            ApprovedPayloadHash = ApprovalPayloadHasher.ComputeDamagedStockHash(
                productVariantId, quantity, from.ToString(), to.ToString(), reason),
        };
        db.ApprovalTokens.Add(token);
        await db.SaveChangesAsync();
        return token.Id;
    }

    private static IMediator NewMediator(BoutiqueDbContext db, Guid tenantId, Guid userId)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppDbContext>(db);
        services.AddSingleton<ITenantContext>(new TestTenantContext { TenantId = tenantId });
        services.AddSingleton<ICurrentUserContext>(new TestUserContext { UserId = userId, TenantId = tenantId });
        services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblyContaining<DisposeStock_Handler>());
        return services.BuildServiceProvider().GetRequiredService<IMediator>();
    }

    [Fact]
    public async Task SellableToDamaged_NoApprovalRequired()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var variantId = await SeedStock(db, tenantId, 10m, 60m);

        var mediator = NewMediator(db, tenantId, userId);
        var result = await mediator.Send(new DisposeStock_Command
        {
            ProductVariantId = variantId,
            Quantity = 3m,
            From = StockDisposition.Sellable,
            To = StockDisposition.Damaged,
            Reason = "Discovered defect at pick",
        });

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(7m, result.Data!.SellableAfter);
        Assert.Equal(3m, result.Data.DamagedAfter);

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task SellableToDamaged_InvariantHold()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var variantId = await SeedStock(db, tenantId, 10m, 60m);

        var mediator = NewMediator(db, tenantId, userId);
        await mediator.Send(new DisposeStock_Command
        {
            ProductVariantId = variantId, Quantity = 3m,
            From = StockDisposition.Sellable, To = StockDisposition.Damaged,
            Reason = "test",
        });

        var stock = await db.InventoryStocks.IgnoreQueryFilters()
            .FirstAsync(s => s.TenantId == tenantId && s.ProductVariantId == variantId);
        var totalValue = (stock.TotalCostValue ?? 0m) + (stock.DamagedCostValue ?? 0m)
                       + (stock.QuarantinedCostValue ?? 0m) + (stock.WrittenOffCostValue ?? 0m);
        Assert.Equal(600m, totalValue);

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task WriteOff_RequiresApproval()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var variantId = await SeedStock(db, tenantId, 10m, 60m, damagedQty: 2m);

        var mediator = NewMediator(db, tenantId, userId);
        var withoutToken = await mediator.Send(new DisposeStock_Command
        {
            ProductVariantId = variantId, Quantity = 2m,
            From = StockDisposition.Damaged, To = StockDisposition.WrittenOff,
            Reason = "broken",
        });
        Assert.False(withoutToken.IsSuccess);
        Assert.Contains("requires manager approval", withoutToken.Error);

        var tokenId = await SeedApprovalToken(db, tenantId, ApprovalPurpose.DamagedStockWriteOff,
            variantId, 2m, StockDisposition.Damaged, StockDisposition.WrittenOff, "broken");
        var withToken = await mediator.Send(new DisposeStock_Command
        {
            ProductVariantId = variantId, Quantity = 2m,
            From = StockDisposition.Damaged, To = StockDisposition.WrittenOff,
            ApprovalTokenId = tokenId,
            Reason = "broken",
        });
        Assert.True(withToken.IsSuccess, withToken.Error);
        Assert.Equal(0m, withToken.Data!.DamagedAfter);
        Assert.Equal(2m, withToken.Data.WrittenOffAfter);

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Reinstatement_RequiresApproval_ThenSucceeds()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var variantId = await SeedStock(db, tenantId, 10m, 60m, damagedQty: 3m);

        var mediator = NewMediator(db, tenantId, userId);
        var tokenId = await SeedApprovalToken(db, tenantId, ApprovalPurpose.DamagedStockReinstatement,
            variantId, 2m, StockDisposition.Damaged, StockDisposition.Sellable, "repaired");
        var result = await mediator.Send(new DisposeStock_Command
        {
            ProductVariantId = variantId, Quantity = 2m,
            From = StockDisposition.Damaged, To = StockDisposition.Sellable,
            ApprovalTokenId = tokenId,
            Reason = "repaired",
        });

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(12m, result.Data!.SellableAfter);
        Assert.Equal(1m, result.Data.DamagedAfter);

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task WrittenOff_IsTerminal()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var variantId = await SeedStock(db, tenantId, 10m, 60m);

        var mediator = NewMediator(db, tenantId, userId);
        var result = await mediator.Send(new DisposeStock_Command
        {
            ProductVariantId = variantId, Quantity = 1m,
            From = StockDisposition.WrittenOff, To = StockDisposition.Sellable,
            Reason = "attempted resurrection",
        });

        Assert.False(result.IsSuccess);
        Assert.Contains("terminal", result.Error);

        await tx.RollbackAsync();
    }
}