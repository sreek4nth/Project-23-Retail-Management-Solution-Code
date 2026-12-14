using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.PurchaseReturns;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Identity;
using BoutiquePOS.Infrastructure.Persistence;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BoutiquePOS.Tests;

public class PostPurchaseReturn_Tests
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
        public string Role { get; set; } = "BoutiqueOwner";
    }

    private class TestAuditLog : IAuditLogService
    {
        public List<AuditAction> Actions { get; } = new();
        public Task LogAsync(AuditAction action, string entityType, string description,
            Guid? entityId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description,
            Guid? entityId = null) => Actions.Add(action);
    }

    // C4 final run, G-04: every return needs a manager/owner approval (email + PIN).
    private const string ManagerPin = "2468";
    private static string MgrEmail(Guid tenantId) => $"pr-manager-{tenantId:N}@pr.example";

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var opts = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        return new BoutiqueDbContext(opts, new TestTenantContext { TenantId = tenantId });
    }

    private static async Task<(Guid supplierId, Guid variantId, Guid grLineId)> SeedContext(
        BoutiqueDbContext db, Guid tenantId, decimal receivedQty, decimal receivedCost,
        bool seedStock = true, decimal? averageCost = 62m)
    {
        var supplier = new Supplier
        {
            TenantId = tenantId,
            SupplierCode = "SUP-" + Guid.NewGuid().ToString("N").Substring(0, 8),
            Name = "Test Supplier", IsActive = true, SupplierType = SupplierType.General,
            CreatedAt = DateTime.UtcNow,
        };
        db.Suppliers.Add(supplier);

        if (!await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email == MgrEmail(tenantId)))
            db.Users.Add(new User
            {
                TenantId = tenantId, Email = MgrEmail(tenantId), PasswordHash = "x",
                FullName = "PR Manager", Role = UserRole.StoreManager, IsActive = true,
                PinHash = new PasswordHasher().Hash(ManagerPin), PinSetAt = DateTime.UtcNow,
            });

        var category = new Category
        {
            TenantId = tenantId, Name = "Cat-" + Guid.NewGuid().ToString("N").Substring(0, 8), IsActive = true, CreatedAt = DateTime.UtcNow,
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
            SellingPrice = 100m, CostPrice = 60m, CreatedAt = DateTime.UtcNow,
        };
        db.ProductVariants.Add(variant);

        var po = new PurchaseOrder
        {
            TenantId = tenantId, SupplierId = supplier.Id,
            PoNumber = "PO-" + Guid.NewGuid().ToString("N").Substring(0, 8),
            OrderDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Status = PurchaseOrderStatus.Approved, CreatedAt = DateTime.UtcNow,
        };
        var poLine = new PurchaseOrderLineItem
        {
            TenantId = tenantId, PurchaseOrderId = po.Id, ProductVariantId = variant.Id,
            OrderedQuantity = receivedQty, ExpectedCostPrice = receivedCost, CreatedAt = DateTime.UtcNow,
        };
        po.LineItems.Add(poLine);
        db.PurchaseOrders.Add(po);

        var gr = new GoodsReceipt
        {
            TenantId = tenantId, PurchaseOrderId = po.Id,
            ReceiptNumber = "GRN-" + Guid.NewGuid().ToString("N").Substring(0, 8),
            ReceivedDate = DateOnly.FromDateTime(DateTime.UtcNow),
            ReceivedByUserId = Guid.NewGuid(), CreatedAt = DateTime.UtcNow,
        };
        var grLine = new GoodsReceiptLineItem
        {
            TenantId = tenantId, GoodsReceiptId = gr.Id, PurchaseOrderLineItemId = poLine.Id,
            ReceivedQuantity = receivedQty, ActualCostPrice = receivedCost, CreatedAt = DateTime.UtcNow,
        };
        gr.LineItems.Add(grLine);
        db.GoodsReceipts.Add(gr);

        if (seedStock)
        {
            var stock = new InventoryStock
            {
                TenantId = tenantId, ProductVariantId = variant.Id,
                QuantityOnHand = receivedQty,
                AverageCost = averageCost,
                TotalCostValue = averageCost.HasValue ? receivedQty * averageCost.Value : null,
                LastUpdatedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow,
            };
            db.InventoryStocks.Add(stock);
        }

        await db.SaveChangesAsync();
        return (supplier.Id, variant.Id, grLine.Id);
    }

    private static IMediator NewMediator(BoutiqueDbContext db, Guid tenantId, Guid userId,
        string role = "BoutiqueOwner", TestAuditLog? audit = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppDbContext>(db);
        services.AddSingleton<ITenantContext>(new TestTenantContext { TenantId = tenantId });
        services.AddSingleton<ICurrentUserContext>(new TestUserContext { UserId = userId, TenantId = tenantId, Role = role });
        services.AddSingleton<IPasswordHasher>(new PasswordHasher());
        services.AddSingleton<IAuditLogService>(audit ?? new TestAuditLog());
        services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblyContaining<PostPurchaseReturn_Handler>());
        return services.BuildServiceProvider().GetRequiredService<IMediator>();
    }

    [Fact]
    public async Task TraceableCost_UsesGRLineActualCost()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var (supplierId, variantId, grLineId) = await SeedContext(db, tenantId, 10m, 60m);

        var mediator = NewMediator(db, tenantId, userId);
        var result = await mediator.Send(new PostPurchaseReturn_Command
        {
            ManagerEmail = MgrEmail(tenantId), Pin = ManagerPin,
            SupplierId = supplierId,
            ReturnDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Reason = "Test return",
            Lines = new()
            {
                new PostPurchaseReturn_LineInput
                {
                    LineNumber = 1, ProductVariantId = variantId,
                    GoodsReceiptLineItemId = grLineId,
                    ReturnedQuantity = 2m,
                }
            }
        });

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal("Posted", result.Data!.State);
        Assert.Equal(2m, result.Data.Lines[0].ReturnedQuantity);
        Assert.Equal(60m, result.Data.Lines[0].UnitCost);
        Assert.Equal(120m, result.Data.Lines[0].CostValue);
        Assert.False(result.Data.Lines[0].IsEstimated);

        // Ledger credit
        var supplierLedger = await db.SupplierLedgers.IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId).ToListAsync();
        Assert.Single(supplierLedger);
        Assert.Equal(SupplierLedgerMovementType.PurchaseReturnCredit, supplierLedger[0].MovementType);
        Assert.Equal(-120m, supplierLedger[0].AmountDelta);

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task EstimatedCost_UsesAverageCost_WhenNoGRLink()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var (supplierId, variantId, _) = await SeedContext(db, tenantId, 10m, 60m, seedStock: true, averageCost: 62m);

        var mediator = NewMediator(db, tenantId, userId);
        var result = await mediator.Send(new PostPurchaseReturn_Command
        {
            ManagerEmail = MgrEmail(tenantId), Pin = ManagerPin,
            SupplierId = supplierId,
            ReturnDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Reason = "Untraceable",
            Lines = new()
            {
                new PostPurchaseReturn_LineInput
                {
                    LineNumber = 1, ProductVariantId = variantId,
                    GoodsReceiptLineItemId = null,
                    ReturnedQuantity = 1m,
                }
            }
        });

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(62m, result.Data!.Lines[0].UnitCost);
        Assert.True(result.Data.Lines[0].IsEstimated);
        Assert.Contains("estimated from current AverageCost", result.Data.Lines[0].EstimatedReason);

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task ZeroCost_WhenNoGRLinkAndNoAverageCost()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var (supplierId, variantId, _) = await SeedContext(db, tenantId, 10m, 60m, seedStock: true, averageCost: null);

        var mediator = NewMediator(db, tenantId, userId);
        var result = await mediator.Send(new PostPurchaseReturn_Command
        {
            ManagerEmail = MgrEmail(tenantId), Pin = ManagerPin,
            SupplierId = supplierId,
            ReturnDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Reason = "Untraceable zero",
            Lines = new()
            {
                new PostPurchaseReturn_LineInput
                {
                    LineNumber = 1, ProductVariantId = variantId,
                    GoodsReceiptLineItemId = null,
                    ReturnedQuantity = 1m,
                }
            }
        });

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(0m, result.Data!.Lines[0].UnitCost);
        Assert.True(result.Data.Lines[0].IsEstimated);
        Assert.Contains("zero recorded for audit", result.Data.Lines[0].EstimatedReason);

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task StockAndLedgerEffects_DecrementedCorrectly()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var (supplierId, variantId, grLineId) = await SeedContext(db, tenantId, 10m, 60m, seedStock: true, averageCost: 60m);

        var mediator = NewMediator(db, tenantId, userId);
        var result = await mediator.Send(new PostPurchaseReturn_Command
        {
            ManagerEmail = MgrEmail(tenantId), Pin = ManagerPin,
            SupplierId = supplierId,
            ReturnDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Reason = "Stock test",
            Lines = new()
            {
                new PostPurchaseReturn_LineInput
                {
                    LineNumber = 1, ProductVariantId = variantId,
                    GoodsReceiptLineItemId = grLineId,
                    ReturnedQuantity = 3m,
                }
            }
        });

        Assert.True(result.IsSuccess, result.Error);

        var stock = await db.InventoryStocks.IgnoreQueryFilters()
            .FirstAsync(s => s.TenantId == tenantId && s.ProductVariantId == variantId);
        Assert.Equal(7m, stock.QuantityOnHand);
        Assert.Equal(420m, stock.TotalCostValue);

        var invLedger = await db.InventoryLedger.IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId && l.ProductVariantId == variantId).ToListAsync();
        Assert.Single(invLedger);
        Assert.Equal(MovementType.PurchaseReturn, invLedger[0].MovementType);
        Assert.Equal(-3m, invLedger[0].QuantityChange);
        Assert.Equal(-180m, invLedger[0].CostDelta);
        Assert.Equal(60m, invLedger[0].UnitCost);

        await tx.RollbackAsync();
    }

    // ---------------- C4 final run, G-04: purchase-return hardening ----------------

    private static PostPurchaseReturn_Command Cmd(Guid tenantId, Guid supplierId, Guid variantId,
        Guid? grLineId, decimal qty, string? key = null, string pin = ManagerPin) => new()
    {
        ManagerEmail = MgrEmail(tenantId), Pin = pin, OperationKey = key,
        SupplierId = supplierId,
        ReturnDate = DateOnly.FromDateTime(DateTime.UtcNow),
        Reason = "Damaged in transit",
        Lines = new()
        {
            new PostPurchaseReturn_LineInput
            {
                LineNumber = 1, ProductVariantId = variantId,
                GoodsReceiptLineItemId = grLineId, ReturnedQuantity = qty,
            }
        }
    };

    [Fact]
    public async Task G04_CannotReturnMoreThanReceivedLessAlreadyReturned()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var (supplierId, variantId, grLineId) = await SeedContext(db, tenantId, 10m, 60m);
        var mediator = NewMediator(db, tenantId, Guid.NewGuid());

        var first = await mediator.Send(Cmd(tenantId, supplierId, variantId, grLineId, 6m));
        Assert.True(first.IsSuccess, first.Error);

        var excess = await mediator.Send(Cmd(tenantId, supplierId, variantId, grLineId, 5m));
        Assert.False(excess.IsSuccess);
        Assert.Equal("return_exceeds_eligible", excess.Code);

        var rest = await mediator.Send(Cmd(tenantId, supplierId, variantId, grLineId, 4m));
        Assert.True(rest.IsSuccess, rest.Error);

        var again = await mediator.Send(Cmd(tenantId, supplierId, variantId, grLineId, 1m));
        Assert.Equal("return_exceeds_eligible", again.Code);

        Assert.Equal(2, await db.PurchaseReturns.IgnoreQueryFilters().CountAsync(r => r.TenantId == tenantId));
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task G04_TwoLinesOfOneRequestCannotTogetherExceedTheReceiptLine()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var (supplierId, variantId, grLineId) = await SeedContext(db, tenantId, 10m, 60m);
        var mediator = NewMediator(db, tenantId, Guid.NewGuid());

        var cmd = Cmd(tenantId, supplierId, variantId, grLineId, 6m);
        cmd.Lines.Add(new PostPurchaseReturn_LineInput
        {
            LineNumber = 2, ProductVariantId = variantId, GoodsReceiptLineItemId = grLineId, ReturnedQuantity = 5m,
        });
        var result = await mediator.Send(cmd);
        Assert.False(result.IsSuccess);
        Assert.Equal("return_exceeds_eligible", result.Code);
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task G04_ReceiptLineOfAnotherSupplierOrProduct_IsRefused()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var (supplierA, variantA, grLineA) = await SeedContext(db, tenantId, 10m, 60m);
        var (supplierB, variantB, _) = await SeedContext(db, tenantId, 10m, 60m);
        var mediator = NewMediator(db, tenantId, Guid.NewGuid());

        var wrongSupplier = await mediator.Send(Cmd(tenantId, supplierB, variantA, grLineA, 1m));
        Assert.False(wrongSupplier.IsSuccess);
        Assert.Contains("different supplier", wrongSupplier.Error);

        var wrongProduct = await mediator.Send(Cmd(tenantId, supplierA, variantB, grLineA, 1m));
        Assert.False(wrongProduct.IsSuccess);
        Assert.Contains("does not match", wrongProduct.Error);
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task G04_InsufficientStock_IsRefused_NotClamped()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var (supplierId, variantId, grLineId) = await SeedContext(db, tenantId, 10m, 60m);
        var stock = await db.InventoryStocks.IgnoreQueryFilters()
            .FirstAsync(s => s.TenantId == tenantId && s.ProductVariantId == variantId);
        stock.QuantityOnHand = 2m; stock.TotalCostValue = 120m;   // 8 of the 10 were sold
        await db.SaveChangesAsync();
        var mediator = NewMediator(db, tenantId, Guid.NewGuid());

        var result = await mediator.Send(Cmd(tenantId, supplierId, variantId, grLineId, 3m));
        Assert.False(result.IsSuccess);
        Assert.Equal("insufficient_stock", result.Code);

        await db.Entry(stock).ReloadAsync();
        Assert.Equal(2m, stock.QuantityOnHand);
        Assert.False(await db.SupplierLedgers.IgnoreQueryFilters().AnyAsync(l => l.TenantId == tenantId));
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task G04_SameIdempotencyKey_PostsOnce_ReplaysThenConflicts()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var (supplierId, variantId, grLineId) = await SeedContext(db, tenantId, 10m, 60m);
        var mediator = NewMediator(db, tenantId, Guid.NewGuid());
        var key = "prn-" + Guid.NewGuid().ToString("N");

        var first = await mediator.Send(Cmd(tenantId, supplierId, variantId, grLineId, 2m, key));
        Assert.True(first.IsSuccess, first.Error);
        Assert.False(first.Data!.IsReplay);

        var retry = await mediator.Send(Cmd(tenantId, supplierId, variantId, grLineId, 2m, key));
        Assert.True(retry.IsSuccess, retry.Error);
        Assert.True(retry.Data!.IsReplay);
        Assert.Equal(first.Data.PurchaseReturnId, retry.Data.PurchaseReturnId);

        var different = await mediator.Send(Cmd(tenantId, supplierId, variantId, grLineId, 3m, key));
        Assert.False(different.IsSuccess);
        Assert.Equal("operation_key_conflict", different.Code);

        Assert.Equal(1, await db.PurchaseReturns.IgnoreQueryFilters().CountAsync(r => r.TenantId == tenantId));
        var stock = await db.InventoryStocks.IgnoreQueryFilters()
            .FirstAsync(s => s.TenantId == tenantId && s.ProductVariantId == variantId);
        Assert.Equal(8m, stock.QuantityOnHand);
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task G04_WrongPin_OrCashier_PostsNothing()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var (supplierId, variantId, grLineId) = await SeedContext(db, tenantId, 10m, 60m);

        var badPin = await NewMediator(db, tenantId, Guid.NewGuid())
            .Send(Cmd(tenantId, supplierId, variantId, grLineId, 1m, pin: "0000"));
        Assert.False(badPin.IsSuccess);
        Assert.Equal("Invalid PIN.", badPin.Error);

        var cashier = await NewMediator(db, tenantId, Guid.NewGuid(), role: "Cashier")
            .Send(Cmd(tenantId, supplierId, variantId, grLineId, 1m));
        Assert.False(cashier.IsSuccess);
        Assert.Equal("forbidden", cashier.Code);

        Assert.False(await db.PurchaseReturns.IgnoreQueryFilters().AnyAsync(r => r.TenantId == tenantId));
        Assert.False(await db.InventoryLedger.IgnoreQueryFilters().AnyAsync(l => l.TenantId == tenantId));
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task G04_PostedReturn_WritesApprovalRecordAndAudit()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var (supplierId, variantId, grLineId) = await SeedContext(db, tenantId, 10m, 60m);
        var audit = new TestAuditLog();
        var result = await NewMediator(db, tenantId, Guid.NewGuid(), audit: audit)
            .Send(Cmd(tenantId, supplierId, variantId, grLineId, 2m));
        Assert.True(result.IsSuccess, result.Error);

        var token = await db.ApprovalTokens.IgnoreQueryFilters()
            .SingleAsync(t => t.TenantId == tenantId && t.ReferenceEntityId == result.Data!.PurchaseReturnId);
        Assert.Equal(ApprovalPurpose.PurchaseReturn, token.Purpose);
        Assert.NotNull(token.ConsumedAt);
        Assert.Contains(AuditAction.PurchaseReturnPosted, audit.Actions);
        await tx.RollbackAsync();
    }
}
