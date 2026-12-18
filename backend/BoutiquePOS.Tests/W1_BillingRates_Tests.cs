// W1 slice 7c (NR-06): selling rates on bill lines. The server takes the price from the item's
// rate; a cashier may choose a rate only when the company setting allows it (default OFF);
// the rate used is saved on the sale line; overrides still need manager approval.

using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Features.Billing.Drafts;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Settings;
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

public class W1_BillingRates_Tests
{
    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "StoreManager";
    }

    private sealed record World(BoutiqueDbContext Db, TenantContext Tenant, Guid VariantId);

    // One item: selling price 100, Rate 2 = 90, no Rate 3. GST 0, so totals equal prices. Rolls back.
    private static async Task WithWorld(Func<World, Task> test)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w1-brate-" + tid.ToString("N")[..8]);
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var cat = new Category { TenantId = tid, Name = "Paints", IsActive = true };
        var prod = new Product { TenantId = tid, Name = "Primer", ProductCode = "PR1", CategoryId = cat.Id, GstRate = 0m, IsActive = true };
        var variant = new ProductVariant { TenantId = tid, ProductId = prod.Id, Sku = "PR1-1L", CostPrice = 50m, SellingPrice = 100m, IsActive = true };
        db.AddRange(cat, prod, variant);
        db.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = variant.Id, QuantityOnHand = 10m, LastUpdatedAt = DateTime.UtcNow });
        db.VariantRates.Add(new VariantRate { TenantId = tid, ProductVariantId = variant.Id, Slot = 2, Price = 90m });
        await db.SaveChangesAsync();

        await test(new World(db, tenant, variant.Id));
    }

    private static async Task SetCompanySetting(World w, string key, string value)
    {
        w.Db.ConfigurationValues.Add(new ConfigurationValue
        {
            TenantId = w.Tenant.TenantId, Key = key, Level = ConfigLevel.Group, ScopeId = Guid.Empty,
            Value = value, Version = 1, IsCurrent = true, ChangedByUserId = Guid.NewGuid(),
        });
        await w.Db.SaveChangesAsync();
    }

    private static async Task<CompleteSale_Handler> Handler(World w, TestUserContext user)
    {
        await TestShifts.EnsureOpenAsync(w.Db, w.Tenant.TenantId, user.UserId);
        return new CompleteSale_Handler(w.Db, w.Tenant, user, new InvoiceNumberGenerator(w.Db, w.Tenant),
            new AuditLogService(w.Db, w.Tenant, user, new HttpContextAccessor()), new StoreCreditService(w.Db));
    }

    private static CompleteSale_Command Cmd(Guid variantId, int? rateSlot, decimal total,
        decimal? overridePrice = null, Guid? tokenId = null) => new()
    {
        Items = new List<CompleteSaleLineInput>
        {
            new() { ProductVariantId = variantId, Quantity = 1, RateSlot = rateSlot, OverrideUnitPrice = overridePrice },
        },
        Payments = new List<CompleteSalePaymentInput>
        {
            new() { PaymentMode = PaymentMode.Cash, Amount = total, CashReceived = total, CashApplied = total, ChangeGiven = 0m },
        },
        AcknowledgedGrandTotal = total,
        ManagerApprovalTokenId = tokenId,
    };

    private static Task<SaleItem> LineOf(World w, Guid saleId) =>
        w.Db.SaleItems.AsNoTracking().FirstAsync(i => i.SaleId == saleId);

    [Fact]
    public void Rate_slot_must_be_1_to_5()
    {
        var v = new CompleteSale_Validator();
        var cmd = Cmd(Guid.NewGuid(), 6, 90m);
        cmd.OperationKey = "op-" + Guid.NewGuid().ToString("N")[..12];
        Assert.Contains(v.Validate(cmd).Errors, e => e.ErrorMessage == "Rate must be between 1 and 5.");
    }

    [PostgreSqlC1Fact]
    public Task Manager_sells_at_the_chosen_rate_and_the_rate_is_saved() => WithWorld(async w =>
    {
        await SetCompanySetting(w, "catalog.rate_name_2", "Wholesale");
        var r = await (await Handler(w, new TestUserContext())).Handle(Cmd(w.VariantId, 2, 90m), default);

        Assert.True(r.IsSuccess, r.Error);
        Assert.Equal(90m, r.Data!.GrandTotal);
        Assert.Equal("Wholesale", r.Data.Items.Single().RateName);
        var line = await LineOf(w, r.Data.SaleId);
        Assert.Equal(90m, line.UnitPrice);
        Assert.Equal(2, line.RateSlotSnapshot);
        Assert.Equal("Wholesale", line.RateNameSnapshot);
        Assert.Null(line.ListUnitPriceSnapshot); // not an override
    });

    [PostgreSqlC1Fact]
    public Task Without_a_rate_the_line_is_priced_as_before() => WithWorld(async w =>
    {
        var r = await (await Handler(w, new TestUserContext { Role = "Cashier" })).Handle(Cmd(w.VariantId, null, 100m), default);

        Assert.True(r.IsSuccess, r.Error);
        var line = await LineOf(w, r.Data!.SaleId);
        Assert.Equal(100m, line.UnitPrice);
        Assert.Null(line.RateSlotSnapshot);
        Assert.Null(line.RateNameSnapshot);
    });

    [PostgreSqlC1Fact]
    public Task Cashier_cannot_choose_a_rate_unless_the_setting_allows_it() => WithWorld(async w =>
    {
        var cashier = new TestUserContext { Role = "Cashier" };
        var refused = await (await Handler(w, cashier)).Handle(Cmd(w.VariantId, 2, 90m), default);
        Assert.Equal("rate_choice_not_allowed", refused.Code);
        Assert.Equal(0, await w.Db.Sales.CountAsync());

        await SetCompanySetting(w, "billing.cashier_can_choose_rate", "true");
        var allowed = await (await Handler(w, cashier)).Handle(Cmd(w.VariantId, 2, 90m), default);
        Assert.True(allowed.IsSuccess, allowed.Error);
        Assert.Equal(90m, (await LineOf(w, allowed.Data!.SaleId)).UnitPrice);
    });

    [PostgreSqlC1Fact]
    public Task A_rate_the_item_does_not_have_is_refused() => WithWorld(async w =>
    {
        var r = await (await Handler(w, new TestUserContext())).Handle(Cmd(w.VariantId, 3, 100m), default);
        Assert.Equal("rate_not_set", r.Code);
        Assert.Contains("has no Rate 3", r.Error);
        Assert.Equal(0, await w.Db.Sales.CountAsync());
    });

    [PostgreSqlC1Fact]
    public Task Override_on_top_of_a_rate_needs_approval_and_keeps_the_rate_as_list_price() => WithWorld(async w =>
    {
        var user = new TestUserContext();
        var handler = await Handler(w, user);
        Assert.Equal("manager_approval_required", (await handler.Handle(Cmd(w.VariantId, 2, 80m, overridePrice: 80m), default)).Code);

        var token = new ApprovalToken
        {
            Purpose = ApprovalPurpose.SaleDiscount, ReferenceEntityType = "Sale", TenantId = w.Tenant.TenantId,
            CashierUserId = user.UserId, ManagerUserId = Guid.NewGuid(), IssuedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddSeconds(60),
            ApprovedPayloadHash = ApprovalPayloadHasher.ComputeHash(ApprovalPurpose.SaleDiscount,
                new[] { new ApprovalPayloadHasher.LineInput(w.VariantId, 1m, null, null, 80m) }, null, null, 80m),
        };
        w.Db.ApprovalTokens.Add(token);
        await w.Db.SaveChangesAsync();

        var r = await handler.Handle(Cmd(w.VariantId, 2, 80m, overridePrice: 80m, tokenId: token.Id), default);
        Assert.True(r.IsSuccess, r.Error);
        var line = await LineOf(w, r.Data!.SaleId);
        Assert.Equal(80m, line.UnitPrice);
        Assert.Equal(90m, line.ListUnitPriceSnapshot); // the chosen rate, not the selling price
        Assert.Equal(2, line.RateSlotSnapshot);
    });

    [PostgreSqlC1Fact]
    public Task Held_bill_is_checked_against_the_chosen_rate() => WithWorld(async w =>
    {
        var user = new TestUserContext();
        async Task<List<string>> Check(string itemJson)
        {
            var draft = new SaleDraft { TenantId = w.Tenant.TenantId, CashierUserId = user.UserId, DraftPayloadJson = $"{{\"items\":[{itemJson}]}}" };
            w.Db.SaleDrafts.Add(draft);
            await w.Db.SaveChangesAsync();
            var r = await new ValidateDraft_Handler(w.Db, w.Tenant, user).Handle(new ValidateDraft_Query { DraftId = draft.Id }, default);
            return r.Data!.Warnings;
        }
        var id = w.VariantId;

        // Selling price changed but the line uses Rate 2 at the same price: no warning.
        Assert.Empty(await Check($"{{\"productVariantId\":\"{id}\",\"productName\":\"Primer\",\"sellingPrice\":95,\"rateSlot\":2,\"rateUnitPrice\":90,\"quantity\":1,\"gstRate\":0}}"));
        // Rate 2 changed since the bill was held.
        Assert.Contains(await Check($"{{\"productVariantId\":\"{id}\",\"productName\":\"Primer\",\"sellingPrice\":100,\"rateSlot\":2,\"rateUnitPrice\":85,\"quantity\":1,\"gstRate\":0}}"),
            m => m.Contains("rate changed from 85.00 to 90.00"));
        // Rate 3 is not set on the item.
        Assert.Contains(await Check($"{{\"productVariantId\":\"{id}\",\"productName\":\"Primer\",\"sellingPrice\":100,\"rateSlot\":3,\"rateUnitPrice\":70,\"quantity\":1,\"gstRate\":0}}"),
            m => m.Contains("no longer set"));
        // No rate: the old selling price check still works.
        Assert.Contains(await Check($"{{\"productVariantId\":\"{id}\",\"productName\":\"Primer\",\"sellingPrice\":95,\"quantity\":1,\"gstRate\":0}}"),
            m => m.Contains("price changed from 95.00 to 100.00"));
    });
}
