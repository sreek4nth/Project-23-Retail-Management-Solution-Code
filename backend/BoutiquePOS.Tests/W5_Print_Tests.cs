using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.Printing.GetHistory;
using BoutiquePOS.Application.Features.Printing.PrintInvoice;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Entities.Tax;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W5 slice 3 (W5-03; NR-21). Printing the same posted invoice again:
//   - the first print is the Original (copy 1), later ones are Reprints (copy 2, 3, ...); two prints at the same moment
//     never both become the Original; the same request (operation ID) is recorded once; the invoice never changes;
//   - a reprint needs a reason when the shop's setting says so; the print profile comes from the counter of the open
//     shift, then the shop, entity and group; the defaults keep today's behaviour (thermal, 80 mm);
//   - a user who cannot see the bill's shop cannot print, see the history or share it, and nothing is recorded;
//   - share builds the text and the bill's mobile for the user to send; it only records that a share was opened;
//   - a test print is recorded in the audit log only.
// All names, numbers and amounts are SYNTHETIC.
public class W5_Print_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private sealed class Audit : IAuditLogService
    {
        public List<AuditAction> Actions { get; } = new();
        public Task LogAsync(AuditAction action, string entityType, string description, Guid? entityId = null, CancellationToken cancellationToken = default)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }
        public void LogInTransaction(AuditAction action, string entityType, string description, Guid? entityId = null) => Actions.Add(action);
    }

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    [PostgreSqlC1Fact]
    public async Task The_same_invoice_is_printed_as_numbered_copies_only_by_users_of_its_shop()
    {
        var options = Options();
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w5-3-print-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), nameof(UserRole.BoutiqueOwner));
        var cashierA = new As(Guid.NewGuid(), nameof(UserRole.Cashier));
        var cashierB = new As(Guid.NewGuid(), nameof(UserRole.Cashier));
        var sfx = tid.ToString("N")[..6];
        Guid shopA, counterA, saleId, sale2Id;
        await using (var seed = new BoutiqueDbContext(options, tenant))
        {
            foreach (var (u, name, role) in new[] { (owner, "Demo Owner", UserRole.BoutiqueOwner), (cashierA, "Demo Cashier A", UserRole.Cashier), (cashierB, "Demo Cashier B", UserRole.Cashier) })
                seed.Users.Add(new User { Id = u.UserId, TenantId = tid, Email = $"{u.UserId:N}@demo.test", PasswordHash = "x", FullName = name, Role = role, IsActive = true });
            seed.GstConfigurations.Add(new GstConfiguration { TenantId = tid, GstRegistrationNumber = "32ABCDE1234F1Z5", LegalBusinessName = "Synthetic Paints Pvt Ltd", IsActive = true, CreatedByUserId = owner.UserId });
            var entity = new LegalEntity { TenantId = tid, Name = "Synthetic Paints Pvt Ltd" };
            var a = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "A1", Name = "Synthetic shop A" };
            var b = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "B1", Name = "Synthetic shop B" };
            var counter = new Counter { TenantId = tid, ShopId = a.Id, Code = "C1", Name = "Counter 1" };
            seed.LegalEntities.Add(entity);
            seed.Shops.AddRange(a, b);
            seed.Counters.Add(counter);
            seed.UserShopGrants.Add(new UserShopGrant { TenantId = tid, UserId = cashierA.UserId, ShopId = a.Id, Capability = ShopCapability.Sell, GrantedByUserId = owner.UserId });
            seed.UserShopGrants.Add(new UserShopGrant { TenantId = tid, UserId = cashierB.UserId, ShopId = b.Id, Capability = ShopCapability.Sell, GrantedByUserId = owner.UserId });
            var category = new Category { TenantId = tid, Name = "Synthetic paints " + sfx };
            var product = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic emulsion", ProductCode = "SYN-P-" + sfx, HsnCode = "3209", GstRate = 18m, IsActive = true };
            var variant = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "SYN-P-" + sfx, SellingPrice = 1180m, IsActive = true };
            seed.Categories.Add(category);
            seed.Products.Add(product);
            seed.ProductVariants.Add(variant);
            Sale Bill(string number)
            {
                var sale = new Sale { TenantId = tid, CashierUserId = cashierA.UserId, ShopId = a.Id, CounterId = counter.Id, SubTotal = 1180m, TaxableTotal = 1000m, GstTotal = 180m, GrandTotal = 1180m, CreatedAt = DateTime.UtcNow };
                seed.Sales.Add(sale);
                seed.SaleItems.Add(new SaleItem { TenantId = tid, SaleId = sale.Id, ProductVariantId = variant.Id, Quantity = 1m, UnitPrice = 1180m, LineTotal = 1180m, TaxableAmount = 1000m, GstAmount = 180m, GstRate = 18m, ProductNameSnapshot = "Synthetic emulsion", SkuSnapshot = variant.Sku, HsnCodeSnapshot = "3209" });
                seed.Invoices.Add(new Invoice
                {
                    TenantId = tid, SaleId = sale.Id, InvoiceNumber = $"{number}-{sfx}", InvoiceDate = DateOnly.FromDateTime(DateTime.UtcNow), GrandTotal = 1180m,
                    GstTypeSnapshot = GstType.Intrastate, SupplierGstinSnapshot = "32ABCDE1234F1Z5", LegalBusinessNameSnapshot = "Synthetic Paints Pvt Ltd",
                    CustomerNameSnapshot = "Synthetic customer", CustomerMobileSnapshot = "90000 00001",
                });
                return sale;
            }
            var s1 = Bill("SYN-PR-1");
            var s2 = Bill("SYN-PR-2");
            await seed.SaveChangesAsync();
            (shopA, counterA, saleId, sale2Id) = (a.Id, counter.Id, s1.Id, s2.Id);
        }
        await using var db = new BoutiqueDbContext(options, tenant);
        var audit = new Audit();

        Task<BoutiquePOS.Application.Common.Result<PrintInvoice_Response>> Print(As who, Guid sale, string? key = null, string? reason = null, string format = "Thermal")
        {
            db.ChangeTracker.Clear();
            return new PrintInvoice_Handler(db, tenant, who, audit).Handle(new PrintInvoice_Command { SaleId = sale, ReceiptFormat = format, Reason = reason, OperationKey = key }, default);
        }
        async Task<int> Logs(Guid sale) =>
            await db.InvoicePrintLogs.AsNoTracking().CountAsync(p => p.InvoiceId == db.Invoices.Where(i => i.SaleId == sale).Select(i => i.Id).First());

        // A cashier of another shop: refused, and nothing is recorded.
        Assert.Equal(PrintErrors.NotFound, (await Print(cashierB, saleId)).Code);
        Assert.Equal(0, await Logs(saleId));
        Assert.Empty(audit.Actions);

        // The first print is the Original (copy 1); the next is a Reprint (copy 2); the same request again is copy 2 once.
        var first = await Print(cashierA, saleId);
        Assert.True(first.IsSuccess, first.Error);
        Assert.Equal(("Original", 1, "80mm", "thermal"), (first.Data!.PrintType, first.Data.CopyNumber, first.Data.Profile.ReceiptWidth, first.Data.Profile.DefaultFormat));
        Assert.Equal(1180m, first.Data.Invoice.GrandTotal);
        var second = await Print(cashierA, saleId, key: "w5-3-print-key-" + sfx, format: "A4");
        Assert.Equal(("Reprint", 2, "A4"), (second.Data!.PrintType, second.Data.CopyNumber, second.Data.ReceiptFormat));
        var again = await Print(cashierA, saleId, key: "w5-3-print-key-" + sfx, format: "A4");
        Assert.Equal((second.Data.PrintLogId, 2), (again.Data!.PrintLogId, again.Data.CopyNumber));
        Assert.Equal(2, await Logs(saleId));
        Assert.Equal(OperationClaim.KeyConflict, (await Print(cashierA, saleId, key: "w5-3-print-key-" + sfx, reason: "different")).Code);
        Assert.Equal(PrintErrors.Invalid, (await Print(cashierA, saleId, format: "Laser")).Code);

        // The shop now requires a reason for a reprint.
        db.ConfigurationValues.Add(new ConfigurationValue { TenantId = tid, Key = "print.reprint_reason_required", Level = ConfigLevel.Shop, ScopeId = shopA, Value = "true", Version = 1, IsCurrent = true, ChangedByUserId = owner.UserId });
        await db.SaveChangesAsync();
        Assert.Equal(PrintErrors.ReasonRequired, (await Print(cashierA, saleId)).Code);
        var third = await Print(cashierA, saleId, reason: "Customer lost the bill");
        Assert.Equal(("Reprint", 3), (third.Data!.PrintType, third.Data.CopyNumber));
        Assert.True(third.Data.Profile.ReprintReasonRequired);
        Assert.Equal(3, await Logs(saleId));

        // History: the shop's cashier sees the copies and the reason; another shop's cashier does not.
        db.ChangeTracker.Clear();
        var history = await new GetPrintHistory_Handler(db, tenant, cashierA).Handle(new GetPrintHistory_Query { SaleId = saleId }, default);
        Assert.Equal(new int?[] { 3, 2, 1 }, history.Data!.Select(h => h.CopyNumber).ToArray());
        Assert.Equal("Customer lost the bill", history.Data[0].Reason);
        db.ChangeTracker.Clear();
        Assert.False((await new GetPrintHistory_Handler(db, tenant, cashierB).Handle(new GetPrintHistory_Query { SaleId = saleId }, default)).IsSuccess);

        // Printing changed nothing on the bill.
        db.ChangeTracker.Clear();
        var bill = await db.Sales.AsNoTracking().Include(s => s.Invoice).SingleAsync(s => s.Id == saleId);
        Assert.Equal((1180m, $"SYN-PR-1-{sfx}", (DateTime?)null), (bill.GrandTotal, bill.Invoice!.InvoiceNumber, bill.VoidedAt));

        // Two first prints at the same moment: exactly one Original, copies 1 and 2.
        var parallel = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
        {
            await using var own = new BoutiqueDbContext(options, tenant);
            // A reason is given because the shop now requires one for the copy that becomes the reprint.
            return await new PrintInvoice_Handler(own, tenant, cashierA, new Audit()).Handle(new PrintInvoice_Command { SaleId = sale2Id, Reason = "Synthetic parallel print" }, default);
        }));
        Assert.All(parallel, r => Assert.True(r.IsSuccess, r.Error));
        Assert.Equal(new[] { 1, 2 }, parallel.Select(r => r.Data!.CopyNumber).OrderBy(n => n).ToArray());
        Assert.Single(parallel, r => r.Data!.PrintType == "Original");

        // Print profile: the counter of the open shift wins (58 mm); the owner without a shift gets the shop's (80 mm).
        db.ConfigurationValues.Add(new ConfigurationValue { TenantId = tid, Key = "print.receipt_width", Level = ConfigLevel.Counter, ScopeId = counterA, Value = "58mm", Version = 1, IsCurrent = true, ChangedByUserId = owner.UserId });
        db.Shifts.Add(new Shift { TenantId = tid, StoreId = tid, ShopId = shopA, CounterId = counterA, CashierUserId = cashierA.UserId, OpenedByUserId = cashierA.UserId, OpenedAt = DateTime.UtcNow, BusinessDate = DateOnly.FromDateTime(DateTime.UtcNow), OpeningFloat = 0m, Status = ShiftStatus.Open });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var cashierProfile = await new GetPrintProfile_Handler(db, tenant, cashierA).Handle(new GetPrintProfile_Query(), default);
        Assert.Equal(("58mm", counterA), (cashierProfile.Data!.ReceiptWidth, cashierProfile.Data.CounterId!.Value));
        db.ChangeTracker.Clear();
        var ownerProfile = await new GetPrintProfile_Handler(db, tenant, owner).Handle(new GetPrintProfile_Query { ShopId = shopA }, default);
        Assert.Equal("80mm", ownerProfile.Data!.ReceiptWidth);
        db.ChangeTracker.Clear();
        Assert.Equal(PrintErrors.NotFound, (await new GetPrintProfile_Handler(db, tenant, cashierB).Handle(new GetPrintProfile_Query { ShopId = shopA }, default)).Code);

        // Test print: only an audit line; no print log.
        var before = await db.InvoicePrintLogs.AsNoTracking().CountAsync();
        audit.Actions.Clear();
        db.ChangeTracker.Clear();
        var test = await new TestPrint_Handler(db, tenant, cashierA, audit).Handle(new TestPrint_Command { Format = "Thermal" }, default);
        Assert.True(test.IsSuccess, test.Error);
        Assert.Equal(("58mm", "A1 · Synthetic shop A"), (test.Data!.Profile.ReceiptWidth, test.Data.ShopLabel));
        Assert.Equal(new[] { AuditAction.PrintTested }, audit.Actions);
        Assert.Equal(before, await db.InvoicePrintLogs.AsNoTracking().CountAsync());
        db.ChangeTracker.Clear();
        Assert.Equal(PrintErrors.Invalid, (await new TestPrint_Handler(db, tenant, cashierA, audit).Handle(new TestPrint_Command { Format = "Laser" }, default)).Code);

        // Share: the text and the bill's mobile (with 91) for the user to send; only "share opened" is recorded.
        audit.Actions.Clear();
        db.ChangeTracker.Clear();
        var share = await new ShareInvoice_Handler(db, tenant, cashierA, audit).Handle(new ShareInvoice_Command { SaleId = saleId, Channel = "whatsapp" }, default);
        Assert.True(share.IsSuccess, share.Error);
        Assert.Equal("919000000001", share.Data!.Phone);
        Assert.Contains($"SYN-PR-1-{sfx}", share.Data.Text);
        Assert.Contains("1180.00", share.Data.Text);
        Assert.Equal(new[] { AuditAction.InvoiceShareOpened }, audit.Actions);
        db.ChangeTracker.Clear();
        Assert.Equal(PrintErrors.NotFound, (await new ShareInvoice_Handler(db, tenant, cashierB, audit).Handle(new ShareInvoice_Command { SaleId = saleId, Channel = "whatsapp" }, default)).Code);
        db.ChangeTracker.Clear();
        Assert.Equal(PrintErrors.Invalid, (await new ShareInvoice_Handler(db, tenant, cashierA, audit).Handle(new ShareInvoice_Command { SaleId = saleId, Channel = "sms" }, default)).Code);
    }
}
