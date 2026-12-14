using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.DamagedStock;
using BoutiquePOS.Application.Features.PurchaseReturns;
using BoutiquePOS.Application.Features.SupplierBills;
using BoutiquePOS.Application.Features.SupplierPayments;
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

public class PhaseC_GoldenDay_Tests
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

    private static IMediator NewMediator(BoutiqueDbContext db, Guid tenantId, Guid userId)
    {
        TestShifts.EnsureOpenAsync(db, tenantId, userId).GetAwaiter().GetResult(); // C4 P0-6
        var services = new ServiceCollection();
        services.AddSingleton<IAppDbContext>(db);
        services.AddSingleton<ITenantContext>(new TestTenantContext { TenantId = tenantId });
        services.AddSingleton<ICurrentUserContext>(new TestUserContext { UserId = userId, TenantId = tenantId });
        services.AddSingleton<IAuditLogService, TestAuditLog>();
        services.AddSingleton<IPasswordHasher>(new PasswordHasher());   // C4 G-04: purchase returns need manager PIN
        services.AddMediatR(cfg =>
        {
            cfg.RegisterServicesFromAssemblyContaining<PostSupplierBill_Handler>();
            cfg.RegisterServicesFromAssemblyContaining<PostPurchaseReturn_Handler>();
            cfg.RegisterServicesFromAssemblyContaining<RecordSupplierPayment_Handler>();
            cfg.RegisterServicesFromAssemblyContaining<DisposeStock_Handler>();
        });
        return services.BuildServiceProvider().GetRequiredService<IMediator>();
    }

    [Fact]
    public async Task PhaseC_GoldenDay_Reconciles()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var mediator = NewMediator(db, tenantId, userId);

        var supplier = new Supplier
        {
            TenantId = tenantId,
            SupplierCode = "SUP-" + Guid.NewGuid().ToString("N").Substring(0, 8),
            Name = "Golden Supplier", IsActive = true, SupplierType = SupplierType.General,
            CreatedAt = DateTime.UtcNow,
        };
        db.Suppliers.Add(supplier);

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
            SellingPrice = 100m, CostPrice = 60m, CreatedAt = DateTime.UtcNow,
        };
        db.ProductVariants.Add(variant);

        db.InventoryStocks.Add(new InventoryStock
        {
            TenantId = tenantId, ProductVariantId = variant.Id,
            QuantityOnHand = 10m, AverageCost = 60m, TotalCostValue = 600m,
            LastUpdatedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow,
        });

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
            OrderedQuantity = 5m, ExpectedCostPrice = 66m, CreatedAt = DateTime.UtcNow,
        };
        po.LineItems.Add(poLine);
        db.PurchaseOrders.Add(po);

        var gr = new GoodsReceipt
        {
            TenantId = tenantId, PurchaseOrderId = po.Id,
            ReceiptNumber = "GRN-" + Guid.NewGuid().ToString("N").Substring(0, 8),
            ReceivedDate = DateOnly.FromDateTime(DateTime.UtcNow),
            ReceivedByUserId = userId, CreatedAt = DateTime.UtcNow,
        };
        var grLine = new GoodsReceiptLineItem
        {
            TenantId = tenantId, GoodsReceiptId = gr.Id, PurchaseOrderLineItemId = poLine.Id,
            ReceivedQuantity = 5m, ActualCostPrice = 66m, CreatedAt = DateTime.UtcNow,
        };
        gr.LineItems.Add(grLine);
        db.GoodsReceipts.Add(gr);
        await db.SaveChangesAsync();

        // Manual weighted-average update for the receipt (mirrors GoodsReceipt_Create_Handler).
        {
            var stock = await db.InventoryStocks.IgnoreQueryFilters()
                .FirstAsync(s => s.TenantId == tenantId && s.ProductVariantId == variant.Id);
            var newQty = stock.QuantityOnHand + 5m;
            var newValue = (stock.QuantityOnHand * (stock.AverageCost ?? 0m)) + (5m * 66m);
            stock.QuantityOnHand = newQty;
            stock.AverageCost = newQty > 0 ? newValue / newQty : 0m;
            stock.TotalCostValue = newValue;
            stock.LastUpdatedAt = DateTime.UtcNow;
            stock.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }

        // Step 1 assertion: 15 units, avg 62.00, value 930.00
        {
            var stock = await db.InventoryStocks.IgnoreQueryFilters()
                .FirstAsync(s => s.TenantId == tenantId && s.ProductVariantId == variant.Id);
            Assert.Equal(15m, stock.QuantityOnHand);
            Assert.Equal(62m, stock.AverageCost);
            Assert.Equal(930m, stock.TotalCostValue);
        }

        // Post supplier bill: 5 x 66 = 330
        var bill = await mediator.Send(new PostSupplierBill_Command
        {
            SupplierId = supplier.Id,
            BillNumber = "INV-GD",
            BillDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Lines = new()
            {
                new PostSupplierBill_LineInput
                {
                    LineNumber = 1, ProductVariantId = variant.Id,
                    BilledQuantity = 5m, BilledUnitCost = 66m,
                    LineTaxRate = 0m, LineTaxAmount = 0m,
                    MatchedGoodsReceiptLineItemId = grLine.Id,
                }
            }
        });
        Assert.True(bill.IsSuccess, bill.Error);
        Assert.Equal("Posted", bill.Data!.State);

        // Step 2 assertion: payable 330.00
        {
            var payable = await db.SupplierLedgers.IgnoreQueryFilters()
                .Where(l => l.TenantId == tenantId && l.SupplierId == supplier.Id)
                .SumAsync(l => l.AmountDelta);
            Assert.Equal(330m, payable);
        }

        // Pay supplier 100.00
        var payment = await mediator.Send(new RecordSupplierPayment_Command
        {
            SupplierId = supplier.Id,
            PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Amount = 100m,
            PaymentMode = PaymentMode.Cash,
        });
        Assert.True(payment.IsSuccess, payment.Error);

        // Step 3 assertion: payable 230.00
        {
            var payable = await db.SupplierLedgers.IgnoreQueryFilters()
                .Where(l => l.TenantId == tenantId && l.SupplierId == supplier.Id)
                .SumAsync(l => l.AmountDelta);
            Assert.Equal(230m, payable);
        }

        // C4 final run, G-04: a purchase return needs a manager/owner approval (email + PIN).
        var returnApprover = new User
        {
            TenantId = tenantId, Email = $"gd-manager-{tenantId:N}@gd.example", PasswordHash = "x",
            FullName = "GD Manager", Role = UserRole.StoreManager, IsActive = true,
            PinHash = new PasswordHasher().Hash("2468"), PinSetAt = DateTime.UtcNow,
        };
        db.Users.Add(returnApprover);
        await db.SaveChangesAsync();

        // Purchase return 2 units, traceable to GR at 66.00
        var returnResult = await mediator.Send(new PostPurchaseReturn_Command
        {
            ManagerEmail = returnApprover.Email, Pin = "2468",
            SupplierId = supplier.Id,
            GoodsReceiptId = gr.Id,
            ReturnDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Reason = "Golden-day return",
            Lines = new()
            {
                new PostPurchaseReturn_LineInput
                {
                    LineNumber = 1, ProductVariantId = variant.Id,
                    GoodsReceiptLineItemId = grLine.Id,
                    ReturnedQuantity = 2m,
                }
            }
        });
        Assert.True(returnResult.IsSuccess, returnResult.Error);
        Assert.Equal(66m, returnResult.Data!.Lines[0].UnitCost);
        Assert.Equal(132m, returnResult.Data.Lines[0].CostValue);
        Assert.False(returnResult.Data.Lines[0].IsEstimated);

        // Step 4 assertion: payable 230 - 132 = 98.00
        {
            var payable = await db.SupplierLedgers.IgnoreQueryFilters()
                .Where(l => l.TenantId == tenantId && l.SupplierId == supplier.Id)
                .SumAsync(l => l.AmountDelta);
            Assert.Equal(98m, payable);
        }

        // Step 4b assertion: stock after return = 13 units, value 798, avg 61.3846
        {
            var stock = await db.InventoryStocks.IgnoreQueryFilters()
                .FirstAsync(s => s.TenantId == tenantId && s.ProductVariantId == variant.Id);
            Assert.Equal(13m, stock.QuantityOnHand);
            Assert.Equal(798m, stock.TotalCostValue);
            // 798 / 13 = 61.3846...
            Assert.Equal(798m / 13m, stock.AverageCost);
        }

        // Dispose 1 unit from sellable to damaged
        var dispose = await mediator.Send(new DisposeStock_Command
        {
            ProductVariantId = variant.Id, Quantity = 1m,
            From = StockDisposition.Sellable,
            To = StockDisposition.Damaged,
            Reason = "Golden-day damaged",
        });
        Assert.True(dispose.IsSuccess, dispose.Error);

        // Final reconciliation
        var finalStock = await db.InventoryStocks.IgnoreQueryFilters()
            .FirstAsync(s => s.TenantId == tenantId && s.ProductVariantId == variant.Id);

        Assert.Equal(12m, finalStock.QuantityOnHand);
        Assert.Equal(1m, finalStock.DamagedQuantity);

        // Damaged movement at avg 61.3846: 1 * 61.3846 = 61.3846, rounded to 61.38
        // Sellable: 798 - 61.38 = 736.62
        Assert.Equal(736.62m, finalStock.TotalCostValue);
        Assert.Equal(61.38m, finalStock.DamagedCostValue);

        var totalInventoryValue = (finalStock.TotalCostValue ?? 0m)
                                + (finalStock.DamagedCostValue ?? 0m)
                                + (finalStock.QuarantinedCostValue ?? 0m)
                                + (finalStock.WrittenOffCostValue ?? 0m);
        Assert.Equal(798m, totalInventoryValue);

        // Supplier payable final: 98.00
        var finalPayable = await db.SupplierLedgers.IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId && l.SupplierId == supplier.Id)
            .SumAsync(l => l.AmountDelta);
        Assert.Equal(98m, finalPayable);

        await tx.RollbackAsync();
    }
}