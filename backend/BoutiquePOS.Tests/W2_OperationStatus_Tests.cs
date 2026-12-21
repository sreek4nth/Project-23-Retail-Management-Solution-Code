using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Features.Operations;
using BoutiquePOS.Domain.Entities;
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

// W2 slice 7 (check W2-08): the operation status view tells Posted, Failed, Pending and Uncertain
// apart, gives the reference of a posted operation even when its acknowledgement was lost, keeps a
// failure that happened before commit with its safe error, and filters by key / correlation ID /
// user. A cashier sees own operations only. Data is committed under a fresh synthetic tenant.
public class W2_OperationStatus_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    private static CompleteSale_Command Sale(string key, Guid variantId, decimal paid) => new()
    {
        OperationKey = key,
        Items = new List<CompleteSaleLineInput> { new() { ProductVariantId = variantId, Quantity = 1m } },
        Payments = new List<CompleteSalePaymentInput>
        {
            new() { PaymentMode = PaymentMode.UPI, Amount = paid, ReferenceNumber = "UPI-" + key[^6..], Operator = "Demo cashier" },
        },
    };

    private static async Task<Result<CompleteSale_Response>> PostAsync(BoutiqueDbContext db, TenantContext tenant, As user, CompleteSale_Command command) =>
        await new CompleteSale_Handler(db, tenant, user, new InvoiceNumberGenerator(db, tenant),
            new AuditLogService(db, tenant, user, new HttpContextAccessor()), new StoreCreditService(db)).Handle(command, default);

    private static async Task<ListOperations_Response> ListAsync(BoutiqueDbContext db, TenantContext tenant, As user, ListOperations_Query query)
    {
        var result = await new ListOperations_Handler(db, tenant, user).Handle(query, default);
        Assert.True(result.IsSuccess, result.Error);
        return result.Data!;
    }

    [PostgreSqlC1Fact]
    public async Task Status_view_tells_posted_failed_pending_and_uncertain_apart()
    {
        var options = Options();
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w2-ops-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), "BoutiqueOwner");
        var cashier = new As(Guid.NewGuid(), "Cashier");
        string K(string name) => $"w2-ops-{name}-{Guid.NewGuid():N}"[..40];
        var (failedKey, postedKey, uncertainKey, pendingKey) = (K("fail"), K("post"), K("lost"), K("wait"));

        await using var db = new BoutiqueDbContext(options, tenant);
        db.Users.AddRange(
            new User { Id = owner.UserId, TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true },
            new User { Id = cashier.UserId, TenantId = tid, Email = $"cashier-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Cashier", Role = UserRole.Cashier, IsActive = true });
        var category = new Category { TenantId = tid, Name = "Paints" };
        var product = new Product { TenantId = tid, CategoryId = category.Id, Name = "Primer", ProductCode = "PRM", HsnCode = "3209", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var variant = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "PRM-1L", CostPrice = 60m, SellingPrice = 100m, IsActive = true };
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = variant.Id, QuantityOnHand = 10m, LastUpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        // 1. Failure before commit: the owner pays too little; the sale is refused and nothing posts.
        await OperationJournal.StartAsync(db, tid, OperationJournal.Sale, failedKey, "corr-fail", owner.UserId);
        var refused = await PostAsync(db, tenant, owner, Sale(failedKey, variant.Id, 50m));
        Assert.False(refused.IsSuccess);
        await OperationJournal.FailedAsync(db, tid, OperationJournal.Sale, failedKey, 400, refused.Code, refused.Error);

        // 2. Posted, but the acknowledgement is lost after commit (the finish is never written).
        db.ChangeTracker.Clear();
        await OperationJournal.StartAsync(db, tid, OperationJournal.Sale, postedKey, "corr-post", cashier.UserId);
        var posted = await PostAsync(db, tenant, cashier, Sale(postedKey, variant.Id, 100m));
        Assert.True(posted.IsSuccess, posted.Error);

        // 3. Started long ago, no outcome, nothing posted -> Uncertain. 4. Just started -> Pending.
        await OperationJournal.StartAsync(db, tid, OperationJournal.Sale, uncertainKey, "corr-lost", cashier.UserId);
        await db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE operation_attempts SET ""LastAttemptAt"" = {DateTime.UtcNow.AddMinutes(-10)}
            WHERE ""TenantId"" = {tid} AND ""OperationKey"" = {uncertainKey}");
        await OperationJournal.StartAsync(db, tid, OperationJournal.Sale, pendingKey, "corr-wait", cashier.UserId);

        // A late error for a posted key never turns it into Failed.
        await OperationJournal.FailedAsync(db, tid, OperationJournal.Sale, postedKey, 500, "server_error", "late");

        db.ChangeTracker.Clear();
        var all = await ListAsync(db, tenant, owner, new ListOperations_Query());
        Assert.Equal(4, all.TotalCount);
        var byKey = all.Items.ToDictionary(i => i.OperationKey);
        Assert.Equal(OperationStatusText.Failed, byKey[failedKey].Status);
        Assert.Equal(refused.Code, byKey[failedKey].ErrorCode);
        Assert.Equal("Demo Owner", byKey[failedKey].UserName);
        Assert.Equal(OperationStatusText.Posted, byKey[postedKey].Status);
        Assert.Equal($"Invoice {posted.Data!.InvoiceNumber}", byKey[postedKey].Reference);
        Assert.Equal(posted.Data.SaleId, byKey[postedKey].RecordId);
        Assert.Null(byKey[postedKey].ErrorCode);
        Assert.Equal(OperationStatusText.Uncertain, byKey[uncertainKey].Status);
        Assert.Equal(OperationStatusText.Pending, byKey[pendingKey].Status);

        // Filters: status, correlation ID, user; a cashier sees own operations only.
        Assert.Equal(failedKey, Assert.Single((await ListAsync(db, tenant, owner, new ListOperations_Query { Status = "Failed" })).Items).OperationKey);
        Assert.Equal(uncertainKey, Assert.Single((await ListAsync(db, tenant, owner, new ListOperations_Query { Status = "Uncertain" })).Items).OperationKey);
        Assert.Equal(postedKey, Assert.Single((await ListAsync(db, tenant, owner, new ListOperations_Query { Search = "corr-post" })).Items).OperationKey);
        Assert.Equal(3, (await ListAsync(db, tenant, owner, new ListOperations_Query { UserId = cashier.UserId })).TotalCount);
        var own = await ListAsync(db, tenant, cashier, new ListOperations_Query());
        Assert.Equal(3, own.TotalCount);
        Assert.DoesNotContain(own.Items, i => i.OperationKey == failedKey);

        // Retrying the failed key: Pending again with two attempts; the retry then posts.
        await OperationJournal.StartAsync(db, tid, OperationJournal.Sale, failedKey, "corr-retry", owner.UserId);
        var retry = await ListAsync(db, tenant, owner, new ListOperations_Query { Search = failedKey });
        Assert.Equal((OperationStatusText.Pending, 2, "corr-retry"), (retry.Items[0].Status, retry.Items[0].AttemptCount, retry.Items[0].CorrelationId));
        db.ChangeTracker.Clear();
        var second = await PostAsync(db, tenant, owner, Sale(failedKey, variant.Id, 100m));
        Assert.True(second.IsSuccess, second.Error);
        await OperationJournal.PostedAsync(db, tid, OperationJournal.Sale, failedKey, 200);
        db.ChangeTracker.Clear();
        var done = await ListAsync(db, tenant, owner, new ListOperations_Query { Search = failedKey });
        Assert.Equal(OperationStatusText.Posted, done.Items[0].Status);
        Assert.Null(done.Items[0].ErrorMessage);
        Assert.Equal(2, await db.Sales.CountAsync());
    }

    [Fact]
    public void Posted_results_give_readable_references()
    {
        var item = new OperationItem { OperationType = OperationJournal.Exchange };
        ListOperations_Handler.DescribeResult(item, "{\"SaleReturnId\":\"6f1c2b52-1d1e-4c49-9c34-0f0b1d1c2a11\",\"InvoiceNumber\":\"INV/26-27/0004\",\"ReplacementInvoiceNumber\":\"INV/26-27/0007\"}");
        Assert.Equal("Exchange: return on INV/26-27/0004, new invoice INV/26-27/0007", item.Reference);
        Assert.Equal("return", item.RecordKind);

        var broken = new OperationItem { OperationType = OperationJournal.Sale };
        ListOperations_Handler.DescribeResult(broken, "not json");
        Assert.Null(broken.Reference);
    }
}
