using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.ManagerApproval.VerifyPin;
using BoutiquePOS.Application.Features.SupplierBills;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence;
using BoutiquePOS.Infrastructure.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BoutiquePOS.Tests;

public class SupplierBillDiscrepancy_Tests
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

    private static IPasswordHasher NewHasher() => new PasswordHasher();

    private static async Task<(Guid managerId, string managerEmail, string pin)> SeedManager(
        BoutiqueDbContext db, Guid tenantId)
    {
        var hasher = NewHasher();
        var pin = "1234";
        var manager = new User
        {
            TenantId = tenantId,
            Email = $"mgr-{Guid.NewGuid():N}@test.local",
            FullName = "Test Manager",
            PasswordHash = hasher.Hash("password"),
            PinHash = hasher.Hash(pin),
            Role = UserRole.StoreManager,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
        };
        db.Users.Add(manager);
        await db.SaveChangesAsync();
        return (manager.Id, manager.Email, pin);
    }

    private static async Task<Guid> SeedDisputedBill(
        BoutiqueDbContext db, Guid tenantId, decimal matchedQty = 10m, decimal billedQty = 8m)
    {
        // Seed through PostSupplierBill so the discrepancy line has correct variance fields.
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
            TenantId = tenantId, Name = "Test Category", IsActive = true, CreatedAt = DateTime.UtcNow,
        };
        db.Categories.Add(category);

        var product = new BoutiquePOS.Domain.Entities.Catalog.Product
        {
            TenantId = tenantId, Name = "Test Product", ProductCode = "P-" + Guid.NewGuid().ToString("N").Substring(0, 6),
            CategoryId = category.Id, IsActive = true, CreatedAt = DateTime.UtcNow,
        };
        db.Products.Add(product);

        var variant = new BoutiquePOS.Domain.Entities.Catalog.ProductVariant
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
            OrderedQuantity = matchedQty, ExpectedCostPrice = 60m, CreatedAt = DateTime.UtcNow,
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
            ReceivedQuantity = matchedQty, ActualCostPrice = 60m, CreatedAt = DateTime.UtcNow,
        };
        gr.LineItems.Add(grLine);
        db.GoodsReceipts.Add(gr);
        await db.SaveChangesAsync();

        // Now post a bill with a quantity variance to force Disputed state.
        var services = new ServiceCollection();
        services.AddSingleton<IAppDbContext>(db);
        services.AddSingleton<ITenantContext>(new TestTenantContext { TenantId = tenantId });
        services.AddSingleton<ICurrentUserContext>(new TestUserContext { UserId = Guid.NewGuid(), TenantId = tenantId });
        services.AddSingleton<IAuditLogService, TestAuditLog>();
        services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblyContaining<PostSupplierBill_Handler>());
        var mediator = services.BuildServiceProvider().GetRequiredService<IMediator>();

        var postResult = await mediator.Send(new PostSupplierBill_Command
        {
            SupplierId = supplier.Id,
            BillNumber = "INV-" + Guid.NewGuid().ToString("N").Substring(0, 8),
            BillDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Lines = new()
            {
                new PostSupplierBill_LineInput
                {
                    LineNumber = 1, ProductVariantId = variant.Id,
                    BilledQuantity = billedQty, BilledUnitCost = 60m,
                    LineTaxRate = 0.18m, LineTaxAmount = 86.40m,
                    MatchedGoodsReceiptLineItemId = grLine.Id,
                }
            }
        });

        if (!postResult.IsSuccess)
            throw new Exception("Seed post failed: " + postResult.Error);
        if (postResult.Data!.State != "Disputed")
            throw new Exception("Expected Disputed; got " + postResult.Data.State);

        var billLine = await db.SupplierBillLineItems.IgnoreQueryFilters()
            .FirstAsync(l => l.SupplierBillId == postResult.Data.SupplierBillId);
        return billLine.Id;
    }

    private static IMediator NewMediator(BoutiqueDbContext db, Guid tenantId, Guid userId)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppDbContext>(db);
        services.AddSingleton<ITenantContext>(new TestTenantContext { TenantId = tenantId });
        services.AddSingleton<ICurrentUserContext>(new TestUserContext { UserId = userId, TenantId = tenantId });
        services.AddSingleton<IAuditLogService, TestAuditLog>();
        services.AddSingleton<IPasswordHasher>(NewHasher());
        services.AddMediatR(cfg =>
        {
            cfg.RegisterServicesFromAssemblyContaining<PostSupplierBill_Handler>();
            cfg.RegisterServicesFromAssemblyContaining<IssueSupplierBillDiscrepancyToken_Handler>();
        });
        return services.BuildServiceProvider().GetRequiredService<IMediator>();
    }

    [Fact]
    public async Task FullApprovalFlow_DisputedToPosted()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var (managerId, managerEmail, pin) = await SeedManager(db, tenantId);
        var billLineId = await SeedDisputedBill(db, tenantId, 10m, 8m);

        var mediator = NewMediator(db, tenantId, managerId);

        // 1. Issue discrepancy token
        var issue = await mediator.Send(new IssueSupplierBillDiscrepancyToken_Command
        {
            ManagerEmail = managerEmail,
            Pin = pin,
            SupplierBillLineItemId = billLineId,
        });
        Assert.True(issue.IsSuccess, issue.Error);
        Assert.NotEqual(Guid.Empty, issue.Data!.ApprovalTokenId);

        // 2. Approve discrepancy with token
        var approve = await mediator.Send(new ApproveSupplierBillDiscrepancy_Command
        {
            SupplierBillLineItemId = billLineId,
            ApprovalTokenId = issue.Data.ApprovalTokenId,
        });
        Assert.True(approve.IsSuccess, approve.Error);
        Assert.Equal("Posted", approve.Data!.State);
        Assert.Equal(1, approve.Data.LinesApproved);
        Assert.Equal(0, approve.Data.LinesRemaining);

        // 3. Ledger row written
        var ledger = await db.SupplierLedgers.IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId).ToListAsync();
        Assert.Single(ledger);
        Assert.Equal(SupplierLedgerMovementType.BillPosted, ledger[0].MovementType);

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task ExpiredToken_Rejected()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var (managerId, managerEmail, pin) = await SeedManager(db, tenantId);
        var billLineId = await SeedDisputedBill(db, tenantId, 10m, 8m);

        var mediator = NewMediator(db, tenantId, managerId);
        var issue = await mediator.Send(new IssueSupplierBillDiscrepancyToken_Command
        {
            ManagerEmail = managerEmail,
            Pin = pin,
            SupplierBillLineItemId = billLineId,
        });
        Assert.True(issue.IsSuccess, issue.Error);

        // Manually expire the token
        var token = await db.ApprovalTokens.IgnoreQueryFilters()
            .FirstAsync(t => t.Id == issue.Data!.ApprovalTokenId);
        token.ExpiresAt = DateTime.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();

        var approve = await mediator.Send(new ApproveSupplierBillDiscrepancy_Command
        {
            SupplierBillLineItemId = billLineId,
            ApprovalTokenId = issue.Data.ApprovalTokenId,
        });
        Assert.False(approve.IsSuccess);
        Assert.Contains("expired", approve.Error);

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task TokenLineMismatch_Rejected()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var (managerId, managerEmail, pin) = await SeedManager(db, tenantId);
        var billLineId = await SeedDisputedBill(db, tenantId, 10m, 8m);

        var mediator = NewMediator(db, tenantId, managerId);
        var issue = await mediator.Send(new IssueSupplierBillDiscrepancyToken_Command
        {
            ManagerEmail = managerEmail,
            Pin = pin,
            SupplierBillLineItemId = billLineId,
        });
        Assert.True(issue.IsSuccess, issue.Error);

        // Try to consume the token on a random unrelated line ID
        var approve = await mediator.Send(new ApproveSupplierBillDiscrepancy_Command
        {
            SupplierBillLineItemId = Guid.NewGuid(),
            ApprovalTokenId = issue.Data!.ApprovalTokenId,
        });
        Assert.False(approve.IsSuccess);
        Assert.Contains("does not match", approve.Error);

        await tx.RollbackAsync();
    }
}