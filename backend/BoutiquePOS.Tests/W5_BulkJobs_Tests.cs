using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.Bulk;
using BoutiquePOS.Application.Features.Catalog.Import;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W5 slice 4 (W5-04; NR-24). Catalog import / export as bounded jobs:
//   - preview problems (bad row, the same SKU twice in the file) and a changed saved item are not imported and are
//     kept in the job's rejection log with the reason; the CSV of the log neutralises formula-like text;
//   - the same request sent again (operation ID) returns the first receipt; running the file again imports nothing new;
//   - opening stock of new items needs stock rights at the main shop (or the owner);
//   - while a bulk job runs, a second import or export is refused at once, and a sale is still saved;
//   - the export leaves cost out for a user who may not see cost and gives a manager only their shops' stock;
//   - the row limit comes from the setting; a cashier sees no jobs.
// All names, numbers and amounts are SYNTHETIC.
public class W5_BulkJobs_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private sealed class NoAudit : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description, Guid? entityId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description, Guid? entityId = null) { }
    }

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    [PostgreSqlC1Fact]
    public async Task Import_and_export_run_as_bounded_jobs_with_a_receipt_and_rejection_log()
    {
        var options = Options();
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w5-4-bulk-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), nameof(UserRole.BoutiqueOwner));
        var manager = new As(Guid.NewGuid(), nameof(UserRole.StoreManager));
        var cashier = new As(Guid.NewGuid(), nameof(UserRole.Cashier));
        var sfx = tid.ToString("N")[..6].ToUpperInvariant();
        var categoryName = "Synthetic paints " + sfx;
        Guid shopA, shopB, existingVariant;
        await using (var seed = new BoutiqueDbContext(options, tenant))
        {
            foreach (var (u, name, role) in new[] { (owner, "Demo Owner", UserRole.BoutiqueOwner), (manager, "Demo Manager", UserRole.StoreManager), (cashier, "Demo Cashier", UserRole.Cashier) })
                seed.Users.Add(new User { Id = u.UserId, TenantId = tid, Email = $"{u.UserId:N}@demo.test", PasswordHash = "x", FullName = name, Role = role, IsActive = true });
            var entity = new LegalEntity { TenantId = tid, Name = "Synthetic Paints Pvt Ltd" };
            var a = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "A1", Name = "Synthetic shop A" };   // main shop
            var b = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "B1", Name = "Synthetic shop B" };
            seed.LegalEntities.Add(entity);
            seed.Shops.AddRange(a, b);
            // The manager manages stock at shop B only (not the main shop) and has no cost grant.
            seed.UserShopGrants.Add(new UserShopGrant { TenantId = tid, UserId = manager.UserId, ShopId = b.Id, Capability = ShopCapability.ManageStock, GrantedByUserId = owner.UserId });
            var category = new Category { TenantId = tid, Name = categoryName, IsActive = true };
            var product = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic existing", ProductCode = "SYN-EX-" + sfx, GstRate = 18m, IsActive = true };
            var variant = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "SYN-EX-" + sfx, CostPrice = 60m, SellingPrice = 100m, IsActive = true };
            seed.Categories.Add(category);
            seed.Products.Add(product);
            seed.ProductVariants.Add(variant);
            seed.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = variant.Id, QuantityOnHand = 12m, AverageCost = 60m, LastUpdatedAt = DateTime.UtcNow });
            seed.LocationStocks.Add(new LocationStock { TenantId = tid, ProductVariantId = variant.Id, LocationKind = StockLocationKind.Shop, LocationId = a.Id, ShopId = a.Id, QuantityOnHand = 7m, LastUpdatedAt = DateTime.UtcNow });
            seed.LocationStocks.Add(new LocationStock { TenantId = tid, ProductVariantId = variant.Id, LocationKind = StockLocationKind.Shop, LocationId = b.Id, ShopId = b.Id, QuantityOnHand = 5m, LastUpdatedAt = DateTime.UtcNow });
            await seed.SaveChangesAsync();
            (shopA, shopB, existingVariant) = (a.Id, b.Id, variant.Id);
        }
        await using var db = new BoutiqueDbContext(options, tenant);

        ImportRowInput Row(int n, string sku, string? name = "Synthetic item", decimal selling = 250m, decimal? stock = null, string? code = null) => new()
        {
            RowNumber = n, ProductCode = code ?? "SYN-P" + n + "-" + sfx, ProductName = name, CategoryName = categoryName, GstRate = 18m,
            TaxInclusive = false, Sku = sku, CostPrice = 60m, SellingPrice = selling, StockQuantity = stock,
        };
        var rows = new List<ImportRowInput>
        {
            Row(1, "SYN-NEW1-" + sfx),
            Row(2, "SYN-DUP-" + sfx),
            Row(3, "SYN-DUP-" + sfx),                                          // the same SKU twice in the file
            Row(4, "SYN-BAD-" + sfx, name: null, code: "=CMD-" + sfx),         // no name; formula-like product code
            Row(5, "SYN-EX-" + sfx, name: "Synthetic existing", selling: 999m, code: "SYN-EX-" + sfx),   // changed price of a saved item
        };
        var previewId = Guid.NewGuid();
        Task<Result<CatalogImportJob_Response>> Import(As who, List<ImportRowInput> r, string? key = null)
        {
            db.ChangeTracker.Clear();
            return new RunCatalogImport_Handler(db, tenant, who, new NoAudit()).Handle(new RunCatalogImport_Command
            {
                PreviewBatchId = previewId, BatchHash = "synthetic-hash", FileName = "synthetic.csv", Rows = r, OperationKey = key,
            }, default);
        }
        Task<int> Variants() => db.ProductVariants.AsNoTracking().CountAsync();
        Task<int> Jobs() => db.BulkJobs.AsNoTracking().CountAsync();

        // Opening stock of a new item: the manager (no stock rights at the main shop) is refused; nothing happens.
        var withStock = rows.Select(r => r).ToList();
        withStock[0] = Row(1, "SYN-NEW1-" + sfx, stock: 4m);
        var refused = await Import(manager, withStock);
        Assert.Equal(BulkErrors.Forbidden, refused.Code);
        Assert.Equal((1, 0), (await Variants(), await Jobs()));

        // The manager imports without stock: 2 new items; 3 rows are in the rejection log with the reason.
        var key = "w5-4-import-" + sfx;
        var first = await Import(manager, rows, key);
        Assert.True(first.IsSuccess, first.Error);
        Assert.Equal((2, 0, 1, 3), (first.Data!.ImportedRows, first.Data.AlreadyImportedRows, first.Data.ConflictRows, first.Data.RejectedRows));
        Assert.Equal(3, await Variants());
        db.ChangeTracker.Clear();
        var detail = (await new GetBulkJob_Handler(db, tenant, manager).Handle(new GetBulkJob_Query { JobId = first.Data.JobId }, default)).Data!;
        Assert.Equal(("CatalogImport", "Completed", "Demo Manager", "synthetic.csv"), (detail.Kind, detail.Status, detail.RequestedBy, detail.FileName));
        Assert.Equal(new[] { 3, 4, 5 }, detail.Rejections.Select(r => r.RowNumber).ToArray());
        Assert.Contains("more than once", detail.Rejections[0].Reason);
        Assert.Contains("product_name is required", detail.Rejections[1].Reason);
        Assert.Contains("selling_price", detail.Rejections[2].Reason);
        var rejectionCsv = CsvEscaper.EscapeCsv(GetBulkJob_Handler.RejectionRows(detail));
        Assert.Contains("'=CMD-" + sfx, rejectionCsv);                       // formula-like text is neutralised
        Assert.DoesNotContain(",=CMD", rejectionCsv);

        // The same request again: the same receipt, recorded once. The same file again: nothing new is imported.
        var replay = await Import(manager, rows, key);
        Assert.Equal((first.Data.JobId, 2), (replay.Data!.JobId, replay.Data.ImportedRows));
        Assert.Equal(1, await Jobs());
        var changed = rows.Take(4).ToList();
        Assert.Equal(OperationClaim.KeyConflict, (await Import(manager, changed, key)).Code);
        var rerun = await Import(manager, rows);
        Assert.Equal((0, 2, 3), (rerun.Data!.ImportedRows, rerun.Data.AlreadyImportedRows, rerun.Data.RejectedRows));
        Assert.Equal((3, 2), (await Variants(), await Jobs()));

        // The owner may import opening stock of a new item.
        var ownerStock = await Import(owner, new List<ImportRowInput> { Row(1, "SYN-NEW2-" + sfx, stock: 4m) });
        Assert.True(ownerStock.IsSuccess, ownerStock.Error);
        Assert.Equal(1, ownerStock.Data!.ImportedRows);

        // While a bulk job holds the lock, another import or export is refused at once, and a sale is still saved.
        await using (var other = new BoutiqueDbContext(options, tenant))
        {
            await using var hold = await other.Database.BeginTransactionAsync();
            var lockKey = $"bulkjob:{tid}";
            await other.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))");
            Assert.Equal(BulkErrors.Busy, (await Import(owner, new List<ImportRowInput> { Row(1, "SYN-NEW3-" + sfx) })).Code);
            db.ChangeTracker.Clear();
            Assert.Equal(BulkErrors.Busy, (await new RunCatalogExport_Handler(db, tenant, owner, new NoAudit()).Handle(new RunCatalogExport_Query(), default)).Code);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            await using (var counter = new BoutiqueDbContext(options, tenant))
            {
                var sale = new Sale { TenantId = tid, CashierUserId = cashier.UserId, ShopId = shopA, SubTotal = 118m, TaxableTotal = 100m, GstTotal = 18m, GrandTotal = 118m, CreatedAt = DateTime.UtcNow };
                counter.Sales.Add(sale);
                counter.SaleItems.Add(new SaleItem { TenantId = tid, SaleId = sale.Id, ProductVariantId = existingVariant, Quantity = 1m, UnitPrice = 118m, LineTotal = 118m, TaxableAmount = 100m, GstAmount = 18m, GstRate = 18m, ProductNameSnapshot = "Synthetic existing", SkuSnapshot = "SYN-EX-" + sfx });
                await counter.SaveChangesAsync();
            }
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), "A sale must not wait for a bulk job.");
            await hold.RollbackAsync();
        }
        Assert.Equal(4, await Variants());

        // Export: the manager gets no cost and only shop B's stock; the owner gets cost and the whole stock.
        db.ChangeTracker.Clear();
        var managerExport = await new RunCatalogExport_Handler(db, tenant, manager, new NoAudit()).Handle(new RunCatalogExport_Query(), default);
        Assert.True(managerExport.IsSuccess, managerExport.Error);
        Assert.True(managerExport.Data!.CostHidden);
        Assert.Contains("B1", managerExport.Data.ScopeLabel);
        var mLine = managerExport.Data.Csv.Split('\n').Single(l => l.Contains(",SYN-EX-" + sfx + ","));
        var mCells = mLine.TrimEnd('\r').Split(',');
        Assert.Equal(("", "100", "5"), (mCells[10], mCells[11], mCells[14]));
        db.ChangeTracker.Clear();
        var ownerExport = await new RunCatalogExport_Handler(db, tenant, owner, new NoAudit()).Handle(new RunCatalogExport_Query(), default);
        var oCells = ownerExport.Data!.Csv.Split('\n').Single(l => l.Contains(",SYN-EX-" + sfx + ",")).TrimEnd('\r').Split(',');
        Assert.Equal(("60", "100", "12"), (oCells[10], oCells[11], oCells[14]));
        Assert.Equal(4, ownerExport.Data.Rows);
        db.ChangeTracker.Clear();
        var list = await new ListBulkJobs_Handler(db, tenant, owner).Handle(new ListBulkJobs_Query(), default);
        Assert.Equal(5, list.Data!.Count);
        Assert.Equal(2, list.Data.Count(j => j.Kind == BulkJobKinds.CatalogExport));
        Assert.All(list.Data, j => Assert.True(j.DurationMs >= 0));

        // The row limit comes from the setting; a cashier sees no jobs.
        db.ConfigurationValues.Add(new ConfigurationValue { TenantId = tid, Key = "bulk.max_import_rows", Level = ConfigLevel.Group, ScopeId = Guid.Empty, Value = "100", Version = 1, IsCurrent = true, ChangedByUserId = owner.UserId });
        await db.SaveChangesAsync();
        var many = Enumerable.Range(1, 101).Select(n => Row(n, $"SYN-M{n}-{sfx}")).ToList();
        Assert.Equal(BulkErrors.Invalid, (await Import(owner, many)).Code);
        db.ChangeTracker.Clear();
        Assert.Equal(BulkErrors.Forbidden, (await new ListBulkJobs_Handler(db, tenant, cashier).Handle(new ListBulkJobs_Query(), default)).Code);
        _ = shopB;
    }
}
