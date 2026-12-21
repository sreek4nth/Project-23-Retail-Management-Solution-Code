using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Features.Returns.ProcessReturn;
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

// W2 slice 2b (GAP-W2-003, check W2-02): returns are safe to retry and to race.
// Each request runs on its own DbContext/connection and commits, like two tills
// (data is kept under a fresh synthetic tenant, as in Dcore2ConcurrencyTests).
public class W2_ReturnRetry_Tests
{
    private sealed class Owner : ICurrentUserContext
    {
        public Guid UserId { get; init; }
        public string Role { get; init; } = "BoutiqueOwner";
    }

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        Assert.True(string.Equals("boutiquepos_c1",
            new NpgsqlConnectionStringBuilder(cs).Database, StringComparison.OrdinalIgnoreCase),
            "Integration tests must use boutiquepos_c1.");
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    private sealed record Seeded(TenantContext Tenant, Owner User, Guid SaleId, Guid LineA, Guid LineB);

    // One posted UPI sale with two lines (2 x primer, 2 x enamel). No shops: C4 rules.
    private static async Task<Seeded> SeedSaleAsync(DbContextOptions<BoutiqueDbContext> options, string label)
    {
        var tenant = new TenantContext();
        var tid = Guid.NewGuid();
        tenant.SetTenant(tid, label + "-" + tid.ToString("N")[..8]);
        var user = new Owner { UserId = Guid.NewGuid() };

        await using var db = new BoutiqueDbContext(options, tenant);
        db.Users.Add(new Domain.Entities.User
        {
            Id = user.UserId, TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x",
            FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true,
        });
        var category = new Category { TenantId = tid, Name = "Paints" };
        db.Categories.Add(category);
        var variants = new List<ProductVariant>();
        foreach (var (name, sku) in new[] { ("Wall primer 1 L", "PRIMER-1L"), ("Enamel 1 L", "ENAMEL-1L") })
        {
            var product = new Product
            {
                TenantId = tid, Name = name, ProductCode = "PC-" + sku, HsnCode = "3209",
                CategoryId = category.Id, GstRate = 18m, IsTaxInclusive = true, IsActive = true,
            };
            var variant = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = sku, SellingPrice = 300m, IsActive = true };
            db.Products.Add(product);
            db.ProductVariants.Add(variant);
            db.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = variant.Id, QuantityOnHand = 10, LastUpdatedAt = DateTime.UtcNow });
            variants.Add(variant);
        }
        await db.SaveChangesAsync();

        var sale = await new CompleteSale_Handler(db, tenant, user, new InvoiceNumberGenerator(db, tenant),
                new AuditLogService(db, tenant, user, new HttpContextAccessor()), new StoreCreditService(db))
            .Handle(new CompleteSale_Command
            {
                OperationKey = "w2-sale-" + Guid.NewGuid().ToString("N")[..12],
                Items = variants.Select(v => new CompleteSaleLineInput { ProductVariantId = v.Id, Quantity = 2 }).ToList(),
                Payments = new List<CompleteSalePaymentInput>
                {
                    new() { PaymentMode = PaymentMode.UPI, Amount = 1200m, ReferenceNumber = "UPI-W2-RET", Operator = "Demo cashier" },
                },
            }, default);
        Assert.True(sale.IsSuccess, sale.Error);

        var lines = await db.SaleItems.AsNoTracking().Where(i => i.SaleId == sale.Data!.SaleId)
            .OrderBy(i => i.ProductVariantId == variants[0].Id ? 0 : 1).Select(i => i.Id).ToListAsync();
        return new Seeded(tenant, user, sale.Data!.SaleId, lines[0], lines[1]);
    }

    private static async Task<Result<ProcessReturn_Response>> ReturnAsync(
        DbContextOptions<BoutiqueDbContext> options, Seeded s, ProcessReturn_Command command)
    {
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        return await new ProcessReturn_Handler(db, s.Tenant, s.User).Handle(command, CancellationToken.None);
    }

    private static ProcessReturn_Command Command(Seeded s, string key, params (Guid line, decimal qty)[] lines) => new()
    {
        OriginalSaleId = s.SaleId,
        ReturnReason = "Wrong shade",
        OperationKey = key,
        Items = lines.Select(l => new ReturnItemInput { SaleItemId = l.line, ReturnQuantity = l.qty }).ToList(),
    };

    [PostgreSqlC1Fact]
    public async Task Same_key_sent_twice_at_once_posts_one_return_and_replays_it()
    {
        var options = Options();
        var s = await SeedSaleAsync(options, "w2-ret-key");
        var key = "w2-ret-" + Guid.NewGuid().ToString("N")[..12];

        var results = await Task.WhenAll(
            ReturnAsync(options, s, Command(s, key, (s.LineA, 1m))),
            ReturnAsync(options, s, Command(s, key, (s.LineA, 1m))));

        Assert.All(results, r => Assert.True(r.IsSuccess, r.Error));
        Assert.Single(results.Select(r => r.Data!.SaleReturnId).Distinct());
        Assert.Equal(1, results.Count(r => r.Data!.IsReplay));

        await using var db = new BoutiqueDbContext(options, s.Tenant);
        Assert.Equal(1, await db.SaleReturns.CountAsync(r => r.OriginalSaleId == s.SaleId));
        Assert.Equal(1m, await db.SaleReturnItems.Where(i => i.OriginalSaleItemId == s.LineA).SumAsync(i => i.ReturnQuantity));

        // The same key with a different request is refused, and nothing more is posted.
        var conflict = await ReturnAsync(options, s, Command(s, key, (s.LineA, 1m), (s.LineB, 1m)));
        Assert.Equal("operation_key_conflict", conflict.Code);
        Assert.Equal(1, await db.SaleReturns.CountAsync(r => r.OriginalSaleId == s.SaleId));
    }

    [PostgreSqlC1Fact]
    public async Task Two_multi_line_returns_in_opposite_order_both_post_without_deadlock_or_over_return()
    {
        var options = Options();
        var s = await SeedSaleAsync(options, "w2-ret-race");

        // Lines given in opposite order. Before W2 slice 2b the lock order followed the request,
        // so these two could deadlock; now both lock line A then line B.
        var results = await Task.WhenAll(
            ReturnAsync(options, s, Command(s, "w2-r1-" + Guid.NewGuid().ToString("N")[..12], (s.LineA, 1m), (s.LineB, 1m))),
            ReturnAsync(options, s, Command(s, "w2-r2-" + Guid.NewGuid().ToString("N")[..12], (s.LineB, 1m), (s.LineA, 1m))));
        Assert.All(results, r => Assert.True(r.IsSuccess, r.Error));

        // A third return of the same lines is refused: everything sold has been returned.
        var third = await ReturnAsync(options, s, Command(s, "w2-r3-" + Guid.NewGuid().ToString("N")[..12], (s.LineA, 1m)));
        Assert.False(third.IsSuccess);

        await using var db = new BoutiqueDbContext(options, s.Tenant);
        Assert.Equal(2, await db.SaleReturns.CountAsync(r => r.OriginalSaleId == s.SaleId));
        Assert.Equal(2m, await db.SaleReturnItems.Where(i => i.OriginalSaleItemId == s.LineA).SumAsync(i => i.ReturnQuantity));
        Assert.Equal(2m, await db.SaleReturnItems.Where(i => i.OriginalSaleItemId == s.LineB).SumAsync(i => i.ReturnQuantity));
    }
}
