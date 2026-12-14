using BoutiquePOS.Application.Features.SupplierBills;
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

public class PostSupplierBill_MatchTests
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

    private class TestAuditLog : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description,
            Guid? entityId = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public void LogInTransaction(AuditAction action, string entityType, string description,
            Guid? entityId = null) { }
    }

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var opts = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        return new BoutiqueDbContext(opts, new TestTenantContext { TenantId = tenantId });
    }

    private static async Task<(Guid supplierId, Guid variantId, Guid grLineId)> SeedContext(
        BoutiqueDbContext db, Guid tenantId, decimal receivedQty = 10m, decimal receivedCost = 60m)
    {
        var supplier = new Supplier
        {
            TenantId = tenantId,
            SupplierCode = "SUP-" + Guid.NewGuid().ToString("N").Substring(0, 8),
            Name = "Test Supplier",
            IsActive = true,
            SupplierType = SupplierType.General,
            CreatedAt = DateTime.UtcNow,
        };
        db.Suppliers.Add(supplier);

        var category = new BoutiquePOS.Domain.Entities.Catalog.Category
        {
            TenantId = tenantId,
            Name = "Test Category",
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
        };
        db.Categories.Add(category);

        var product = new BoutiquePOS.Domain.Entities.Catalog.Product
        {
            TenantId = tenantId,
            Name = "Test Product",
            CategoryId = category.Id,
            BrandId = null,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
        };
        db.Products.Add(product);

        var variant = new BoutiquePOS.Domain.Entities.Catalog.ProductVariant
        {
            TenantId = tenantId,
            ProductId = product.Id,
            Sku = "SKU-" + Guid.NewGuid().ToString("N").Substring(0, 8),
            SellingPrice = 100m,
            CostPrice = 60m,
            CreatedAt = DateTime.UtcNow,
        };
        db.ProductVariants.Add(variant);

        var po = new PurchaseOrder
        {
            TenantId = tenantId,
            SupplierId = supplier.Id,
            PoNumber = "PO-" + Guid.NewGuid().ToString("N").Substring(0, 8),
            OrderDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Status = PurchaseOrderStatus.Approved,
            CreatedAt = DateTime.UtcNow,
        };
        var poLine = new PurchaseOrderLineItem
        {
            TenantId = tenantId,
            PurchaseOrderId = po.Id,
            ProductVariantId = variant.Id,
            OrderedQuantity = receivedQty,
            ExpectedCostPrice = receivedCost,
            CreatedAt = DateTime.UtcNow,
        };
        po.LineItems.Add(poLine);
        db.PurchaseOrders.Add(po);

        var gr = new GoodsReceipt
        {
            TenantId = tenantId,
            PurchaseOrderId = po.Id,
            ReceiptNumber = "GRN-" + Guid.NewGuid().ToString("N").Substring(0, 8),
            ReceivedDate = DateOnly.FromDateTime(DateTime.UtcNow),
            ReceivedByUserId = Guid.NewGuid(),
            CreatedAt = DateTime.UtcNow,
        };
        var grLine = new GoodsReceiptLineItem
        {
            TenantId = tenantId,
            GoodsReceiptId = gr.Id,
            PurchaseOrderLineItemId = poLine.Id,
            ReceivedQuantity = receivedQty,
            ActualCostPrice = receivedCost,
            CreatedAt = DateTime.UtcNow,
        };
        gr.LineItems.Add(grLine);
        db.GoodsReceipts.Add(gr);

        await db.SaveChangesAsync();
        return (supplier.Id, variant.Id, grLine.Id);
    }

    private static IMediator NewMediator(BoutiqueDbContext db, Guid tenantId, Guid userId)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppDbContext>(db);
        services.AddSingleton<ITenantContext>(new TestTenantContext { TenantId = tenantId });
        services.AddSingleton<ICurrentUserContext>(new TestUserContext { UserId = userId, TenantId = tenantId });
        services.AddSingleton<IAuditLogService, TestAuditLog>();
        services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblyContaining<PostSupplierBill_Handler>());
        return services.BuildServiceProvider().GetRequiredService<IMediator>();
    }

    [Fact]
    public async Task CleanMatch_PostsBill()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var (supplierId, variantId, grLineId) = await SeedContext(db, tenantId, 10m, 60m);

        var mediator = NewMediator(db, tenantId, userId);
        var result = await mediator.Send(new PostSupplierBill_Command
        {
            SupplierId = supplierId,
            BillNumber = "INV-001",
            BillDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Lines = new()
            {
                new PostSupplierBill_LineInput
                {
                    LineNumber = 1, ProductVariantId = variantId,
                    BilledQuantity = 10m, BilledUnitCost = 60m,
                    LineTaxRate = 0.18m, LineTaxAmount = 108m,
                    MatchedGoodsReceiptLineItemId = grLineId,
                }
            }
        });

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal("Posted", result.Data!.State);
        Assert.Equal("Matched", result.Data.Lines[0].MatchState);

        var ledger = await db.SupplierLedgers.IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId).ToListAsync();
        Assert.Single(ledger);
        Assert.Equal(SupplierLedgerMovementType.BillPosted, ledger[0].MovementType);
        Assert.Equal(708m, ledger[0].AmountDelta);

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task QuantityVariance_BillIsDisputed()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var (supplierId, variantId, grLineId) = await SeedContext(db, tenantId, 10m, 60m);

        var mediator = NewMediator(db, tenantId, userId);
        var result = await mediator.Send(new PostSupplierBill_Command
        {
            SupplierId = supplierId,
            BillNumber = "INV-002",
            BillDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Lines = new()
            {
                new PostSupplierBill_LineInput
                {
                    LineNumber = 1, ProductVariantId = variantId,
                    BilledQuantity = 8m, BilledUnitCost = 60m,
                    LineTaxRate = 0.18m, LineTaxAmount = 86.40m,
                    MatchedGoodsReceiptLineItemId = grLineId,
                }
            }
        });

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal("Disputed", result.Data!.State);
        Assert.Equal("DiscrepancyPendingApproval", result.Data.Lines[0].MatchState);
        Assert.Equal(2m, result.Data.Lines[0].VarianceQuantity);

        var ledger = await db.SupplierLedgers.IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId).ToListAsync();
        Assert.Empty(ledger);

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task PriceVariance_BillIsDisputed()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var (supplierId, variantId, grLineId) = await SeedContext(db, tenantId, 10m, 60m);

        var mediator = NewMediator(db, tenantId, userId);
        var result = await mediator.Send(new PostSupplierBill_Command
        {
            SupplierId = supplierId,
            BillNumber = "INV-003",
            BillDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Lines = new()
            {
                new PostSupplierBill_LineInput
                {
                    LineNumber = 1, ProductVariantId = variantId,
                    BilledQuantity = 10m, BilledUnitCost = 66m,
                    LineTaxRate = 0.18m, LineTaxAmount = 118.80m,
                    MatchedGoodsReceiptLineItemId = grLineId,
                }
            }
        });

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal("Disputed", result.Data!.State);
        Assert.Equal("DiscrepancyPendingApproval", result.Data.Lines[0].MatchState);
        Assert.Equal(-6m, result.Data.Lines[0].VarianceUnitCost);

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task DuplicateBillNumber_Rejected()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var (supplierId, variantId, grLineId) = await SeedContext(db, tenantId, 10m, 60m);

        var mediator = NewMediator(db, tenantId, userId);
        var first = await mediator.Send(new PostSupplierBill_Command
        {
            SupplierId = supplierId,
            BillNumber = "INV-004",
            BillDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Lines = new()
            {
                new PostSupplierBill_LineInput
                {
                    LineNumber = 1, ProductVariantId = variantId,
                    BilledQuantity = 10m, BilledUnitCost = 60m,
                    LineTaxRate = 0.18m, LineTaxAmount = 108m,
                    MatchedGoodsReceiptLineItemId = grLineId,
                }
            }
        });
        Assert.True(first.IsSuccess, first.Error);

        var second = await mediator.Send(new PostSupplierBill_Command
        {
            SupplierId = supplierId,
            BillNumber = "INV-004",
            BillDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Lines = new()
            {
                new PostSupplierBill_LineInput
                {
                    LineNumber = 1, ProductVariantId = variantId,
                    BilledQuantity = 5m, BilledUnitCost = 60m,
                    LineTaxRate = 0.18m, LineTaxAmount = 54m,
                    MatchedGoodsReceiptLineItemId = grLineId,
                }
            }
        });

        Assert.False(second.IsSuccess);
        Assert.Contains("already exists", second.Error);

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task OverBilling_Rejected()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var (supplierId, variantId, grLineId) = await SeedContext(db, tenantId, 10m, 60m);

        var mediator = NewMediator(db, tenantId, userId);
        var first = await mediator.Send(new PostSupplierBill_Command
        {
            SupplierId = supplierId,
            BillNumber = "INV-005A",
            BillDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Lines = new()
            {
                new PostSupplierBill_LineInput
                {
                    LineNumber = 1, ProductVariantId = variantId,
                    BilledQuantity = 4m, BilledUnitCost = 60m,
                    LineTaxRate = 0.18m, LineTaxAmount = 43.20m,
                    MatchedGoodsReceiptLineItemId = grLineId,
                }
            }
        });
        Assert.True(first.IsSuccess, first.Error);
        Assert.Equal("Disputed", first.Data!.State);

        var second = await mediator.Send(new PostSupplierBill_Command
        {
            SupplierId = supplierId,
            BillNumber = "INV-005B",
            BillDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Lines = new()
            {
                new PostSupplierBill_LineInput
                {
                    LineNumber = 1, ProductVariantId = variantId,
                    BilledQuantity = 7m, BilledUnitCost = 60m,
                    LineTaxRate = 0.18m, LineTaxAmount = 75.60m,
                    MatchedGoodsReceiptLineItemId = grLineId,
                }
            }
        });

        Assert.False(second.IsSuccess);
        Assert.Contains("exceeds received quantity", second.Error);

        await tx.RollbackAsync();
    }
}
