using BoutiquePOS.Application.Common.Finance;
using BoutiquePOS.Application.Features.OpeningData;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W6-1a (W6-01; NR-23, NR-24): opening data import of customers, suppliers and opening dues.
//   - preview is a dry run with a status per row and the dues per legal entity; nothing is saved;
//   - import saves only New rows; bad rows, duplicates in the file and conflicts go to the rejection log;
//   - the same request (same key) replays the receipt; the same file again adds nothing;
//   - dues land in the books of the row's shop entity; a supplier due can be paid like a bill;
//   - owner only; rows changed after the preview are refused.
// All names, numbers and amounts are SYNTHETIC.
public class W6_1a_OpeningImport_Tests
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

    private sealed record World(TenantContext Tenant, As Owner, As Manager, Guid ShopA, Guid ShopB, Guid EntityA, Guid EntityB, string Sfx);

    private static async Task<World> SeedAsync(DbContextOptions<BoutiqueDbContext> options)
    {
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w6-1a-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), nameof(UserRole.BoutiqueOwner));
        var manager = new As(Guid.NewGuid(), nameof(UserRole.StoreManager));
        var sfx = tid.ToString("N")[..6].ToUpperInvariant();
        await using var seed = new BoutiqueDbContext(options, tenant);
        foreach (var (u, name, role) in new[] { (owner, "Demo Owner", UserRole.BoutiqueOwner), (manager, "Demo Manager", UserRole.StoreManager) })
            seed.Users.Add(new User { Id = u.UserId, TenantId = tid, Email = $"{u.UserId:N}@demo.test", PasswordHash = "x", FullName = name, Role = role, IsActive = true });
        var ea = new LegalEntity { TenantId = tid, Name = "Synthetic Paints A Pvt Ltd" };
        var eb = new LegalEntity { TenantId = tid, Name = "Synthetic Paints B Traders" };
        var a = new Shop { TenantId = tid, LegalEntityId = ea.Id, Code = "S1", Name = "Synthetic main shop" };   // main shop
        var b = new Shop { TenantId = tid, LegalEntityId = eb.Id, Code = "S2", Name = "Synthetic second shop" };
        seed.LegalEntities.AddRange(ea, eb);
        seed.Shops.AddRange(a, b);
        // An existing customer, saved before the import.
        seed.Customers.Add(new Customer { TenantId = tid, Name = "Synthetic Existing", MobileNumber = "90000" + sfx[..5].Replace('A', '1').Replace('B', '2').Replace('C', '3').Replace('D', '4').Replace('E', '5').Replace('F', '6'), IsActive = true });
        await seed.SaveChangesAsync();
        return new World(tenant, owner, manager, a.Id, b.Id, ea.Id, eb.Id, sfx);
    }

    // Synthetic 10-digit numbers, unique to the world: "8" + 7 digits from the tenant id + the row number.
    private static string Mobile(World w, int n) =>
        "8" + new string(w.Tenant.TenantId.ToString("N").Where(char.IsDigit).Concat("1234567").Take(7).ToArray()) + n.ToString("D2");

    [PostgreSqlC1Fact]
    public async Task Customers_preview_import_and_replay_add_nothing_twice()
    {
        var options = Options();
        var w = await SeedAsync(options);
        await using var db = new BoutiqueDbContext(options, w.Tenant);
        var existing = await db.Customers.AsNoTracking().SingleAsync(c => c.TenantId == w.Tenant.TenantId);
        var rows = new List<OpeningRowInput>
        {
            new() { RowNumber = 1, Name = "Synthetic Customer One", Mobile = Mobile(w, 1) },
            new() { RowNumber = 2, Name = "Synthetic Customer Two", Mobile = Mobile(w, 2).Insert(3, " ") },   // spaces are ignored
            new() { RowNumber = 3, Name = "Synthetic No Mobile" },                                                // invalid
            new() { RowNumber = 4, Name = "Synthetic Customer One again", Mobile = Mobile(w, 1) },               // same mobile twice in the file
            new() { RowNumber = 5, Name = "synthetic existing", Mobile = existing.MobileNumber },                // already there (case ignored)
            new() { RowNumber = 6, Name = "Someone Else", Mobile = existing.MobileNumber },                      // later row, same mobile: duplicate in file
        };

        var preview = await new OpeningPreview_Handler(db, w.Tenant, w.Owner).Handle(new OpeningPreview_Query { Kind = OpeningImportKinds.Customers, Rows = rows }, default);
        Assert.True(preview.IsSuccess, preview.Error);
        var p = preview.Data!;
        Assert.Equal(new[] { "New", "New", "Invalid", "DuplicateInFile", "AlreadyImported", "DuplicateInFile" }, p.Rows.Select(r => r.Status).ToArray());
        Assert.Equal(1, await db.Customers.CountAsync(c => c.TenantId == w.Tenant.TenantId));   // a preview saves nothing

        OpeningImport_Command Import(string key) => new()
            { Kind = OpeningImportKinds.Customers, BatchHash = p.BatchHash, FileName = "customers.csv", Rows = rows, OperationKey = key };
        var first = await new OpeningImport_Handler(db, w.Tenant, w.Owner, new NoAudit()).Handle(Import("w61a-cust-" + w.Sfx), default);
        Assert.True(first.IsSuccess, first.Error);
        Assert.Equal(2, first.Data!.ImportedRows);
        Assert.Equal(1, first.Data.AlreadyImportedRows);
        Assert.Equal(3, first.Data.RejectedRows);
        db.ChangeTracker.Clear();
        Assert.Equal(3, await db.Customers.CountAsync(c => c.TenantId == w.Tenant.TenantId));
        var job = await db.BulkJobs.AsNoTracking().SingleAsync(j => j.Id == first.Data.JobId);
        Assert.Equal("OpeningCustomers", job.Kind);
        Assert.Contains("Mobile number is required.", job.RejectionsJson);

        // Same request again: the first receipt. Same file with a new key: nothing new.
        var replay = await new OpeningImport_Handler(db, w.Tenant, w.Owner, new NoAudit()).Handle(Import("w61a-cust-" + w.Sfx), default);
        Assert.Equal(first.Data.JobId, replay.Data!.JobId);
        var again = await new OpeningImport_Handler(db, w.Tenant, w.Owner, new NoAudit()).Handle(Import("w61a-cust2-" + w.Sfx), default);
        Assert.True(again.IsSuccess, again.Error);
        Assert.Equal(0, again.Data!.ImportedRows);
        Assert.Equal(3, again.Data.AlreadyImportedRows);
        db.ChangeTracker.Clear();
        Assert.Equal(3, await db.Customers.CountAsync(c => c.TenantId == w.Tenant.TenantId));

        // Rows changed after the preview are refused; a manager may not import or preview.
        rows[0].Name = "Synthetic Changed";
        var stale = await new OpeningImport_Handler(db, w.Tenant, w.Owner, new NoAudit()).Handle(Import("w61a-cust3-" + w.Sfx), default);
        Assert.Equal(OpeningImportErrors.StalePreview, stale.Code);
        var manager = await new OpeningPreview_Handler(db, w.Tenant, w.Manager).Handle(new OpeningPreview_Query { Kind = OpeningImportKinds.Customers, Rows = rows }, default);
        Assert.Equal(OpeningImportErrors.Forbidden, manager.Code);
    }

    [PostgreSqlC1Fact]
    public async Task Customer_dues_are_totalled_and_booked_per_entity_and_not_repeated()
    {
        var options = Options();
        var w = await SeedAsync(options);
        await using var db = new BoutiqueDbContext(options, w.Tenant);
        var existing = await db.Customers.AsNoTracking().SingleAsync(c => c.TenantId == w.Tenant.TenantId);
        var asOf = new DateOnly(2026, 12, 31).AddDays(-10);
        var rows = new List<OpeningRowInput>
        {
            new() { RowNumber = 1, Mobile = existing.MobileNumber, Amount = 1200.50m, AsOfDate = asOf, Reference = "OLD-1" },             // main shop -> entity A
            new() { RowNumber = 2, Mobile = existing.MobileNumber, ShopCode = "s2", Amount = 800m, AsOfDate = asOf },                     // entity B
            new() { RowNumber = 3, Mobile = existing.MobileNumber, ShopCode = "S2", Amount = 50m, AsOfDate = asOf },                      // same party + entity again
            new() { RowNumber = 4, Mobile = Mobile(w, 9), Amount = 10m, AsOfDate = asOf },                                                // unknown customer
            new() { RowNumber = 5, Mobile = existing.MobileNumber, ShopCode = "ZZ", Amount = 10m, AsOfDate = asOf },                      // unknown shop
            new() { RowNumber = 6, Mobile = existing.MobileNumber, Amount = -5m, AsOfDate = asOf },                                       // advance: not here
        };
        var preview = await new OpeningPreview_Handler(db, w.Tenant, w.Owner).Handle(new OpeningPreview_Query { Kind = OpeningImportKinds.CustomerDues, Rows = rows }, default);
        Assert.True(preview.IsSuccess, preview.Error);
        var p = preview.Data!;
        Assert.Equal(new[] { "New", "New", "DuplicateInFile", "Invalid", "Invalid", "Invalid" }, p.Rows.Select(r => r.Status).ToArray());
        Assert.Equal(1200.50m, p.EntityTotals.Single(t => t.LegalEntityId == w.EntityA).NewAmount);
        Assert.Equal(800m, p.EntityTotals.Single(t => t.LegalEntityId == w.EntityB).NewAmount);

        var import = await new OpeningImport_Handler(db, w.Tenant, w.Owner, new NoAudit()).Handle(new OpeningImport_Command
            { Kind = OpeningImportKinds.CustomerDues, BatchHash = p.BatchHash, Rows = rows, OperationKey = "w61a-dues-" + w.Sfx }, default);
        Assert.True(import.IsSuccess, import.Error);
        Assert.Equal(2, import.Data!.ImportedRows);
        db.ChangeTracker.Clear();
        var dues = await db.CustomerLedgers.AsNoTracking()
            .Where(l => l.CustomerId == existing.Id && l.ReferenceType == "OpeningBalance").ToListAsync();
        Assert.Equal(1200.50m, dues.Single(d => d.LegalEntityId == w.EntityA).AmountDelta);
        Assert.Equal(w.ShopA, dues.Single(d => d.LegalEntityId == w.EntityA).ShopId);
        Assert.Equal(800m, dues.Single(d => d.LegalEntityId == w.EntityB).AmountDelta);

        // The same file again: already imported, totals move to "already"; a changed amount is a conflict.
        var again = await new OpeningPreview_Handler(db, w.Tenant, w.Owner).Handle(new OpeningPreview_Query { Kind = OpeningImportKinds.CustomerDues, Rows = rows }, default);
        Assert.Equal(new[] { "AlreadyImported", "AlreadyImported" }, again.Data!.Rows.Take(2).Select(r => r.Status).ToArray());
        Assert.Equal(0m, again.Data.EntityTotals.Sum(t => t.NewAmount));
        Assert.Equal(2000.50m, again.Data.EntityTotals.Sum(t => t.AlreadyImportedAmount));
        rows[0].Amount = 1300m;
        var changed = await new OpeningPreview_Handler(db, w.Tenant, w.Owner).Handle(new OpeningPreview_Query { Kind = OpeningImportKinds.CustomerDues, Rows = rows }, default);
        Assert.Equal(OpeningRowStatus.Conflict, changed.Data!.Rows[0].Status);
        db.ChangeTracker.Clear();
        Assert.Equal(2, await db.CustomerLedgers.CountAsync(l => l.CustomerId == existing.Id && l.ReferenceType == "OpeningBalance"));
    }

    [PostgreSqlC1Fact]
    public async Task Suppliers_and_their_opening_dues_import_once_and_the_due_is_payable_in_its_entity()
    {
        var options = Options();
        var w = await SeedAsync(options);
        await using var db = new BoutiqueDbContext(options, w.Tenant);
        var gstin = "32SYNTH" + w.Sfx + "Z1";
        var parties = new List<OpeningRowInput>
        {
            new() { RowNumber = 1, Name = "Synthetic Distributor", Gstin = gstin.ToLowerInvariant(), Mobile = "0484 000 000", City = "Kochi" },
            new() { RowNumber = 2, Name = "Synthetic Local Supplier" },
            new() { RowNumber = 3, Name = "Synthetic Bad GSTIN", Gstin = "12345" },
        };
        var pp = (await new OpeningPreview_Handler(db, w.Tenant, w.Owner).Handle(new OpeningPreview_Query { Kind = OpeningImportKinds.Suppliers, Rows = parties }, default)).Data!;
        Assert.Equal(new[] { "New", "New", "Invalid" }, pp.Rows.Select(r => r.Status).ToArray());
        var made = await new OpeningImport_Handler(db, w.Tenant, w.Owner, new NoAudit()).Handle(new OpeningImport_Command
            { Kind = OpeningImportKinds.Suppliers, BatchHash = pp.BatchHash, Rows = parties, OperationKey = "w61a-sup-" + w.Sfx }, default);
        Assert.True(made.IsSuccess, made.Error);
        Assert.Equal(2, made.Data!.ImportedRows);
        db.ChangeTracker.Clear();
        var distributor = await db.Suppliers.AsNoTracking().Include(s => s.Contact).SingleAsync(s => s.TenantId == w.Tenant.TenantId && s.Name == "Synthetic Distributor");
        Assert.Equal(gstin, distributor.Contact.Gstin);

        var dues = new List<OpeningRowInput>
        {
            new() { RowNumber = 1, Gstin = gstin, ShopCode = "S2", Amount = 15000m, AsOfDate = new DateOnly(2026, 12, 1) },
            new() { RowNumber = 2, Name = "synthetic local supplier", Amount = 2500m, AsOfDate = new DateOnly(2026, 12, 1) },
            new() { RowNumber = 3, Name = "Synthetic Unknown", Amount = 10m, AsOfDate = new DateOnly(2026, 12, 1) },
        };
        var dp = (await new OpeningPreview_Handler(db, w.Tenant, w.Owner).Handle(new OpeningPreview_Query { Kind = OpeningImportKinds.SupplierDues, Rows = dues }, default)).Data!;
        Assert.Equal(new[] { "New", "New", "Invalid" }, dp.Rows.Select(r => r.Status).ToArray());
        var posted = await new OpeningImport_Handler(db, w.Tenant, w.Owner, new NoAudit()).Handle(new OpeningImport_Command
            { Kind = OpeningImportKinds.SupplierDues, BatchHash = dp.BatchHash, Rows = dues, OperationKey = "w61a-sdue-" + w.Sfx }, default);
        Assert.True(posted.IsSuccess, posted.Error);
        Assert.Equal(2, posted.Data!.ImportedRows);

        // The distributor's due is an open "bill" in entity B's books only; nothing in entity A.
        db.ChangeTracker.Clear();
        var openB = await SupplierBillsOpen.ComputeAsync(db, w.Tenant.TenantId, distributor.Id, w.EntityB, default);
        Assert.Equal(15000m, openB.Single().Open);
        Assert.Equal("OPENING-S2", openB.Single().BillNumber);
        Assert.Empty(await SupplierBillsOpen.ComputeAsync(db, w.Tenant.TenantId, distributor.Id, w.EntityA, default));

        // Again with a new key: nothing added.
        var again = await new OpeningImport_Handler(db, w.Tenant, w.Owner, new NoAudit()).Handle(new OpeningImport_Command
            { Kind = OpeningImportKinds.SupplierDues, BatchHash = dp.BatchHash, Rows = dues, OperationKey = "w61a-sdue2-" + w.Sfx }, default);
        Assert.True(again.IsSuccess, again.Error);
        Assert.Equal(0, again.Data!.ImportedRows);
        Assert.Equal(2, again.Data.AlreadyImportedRows);
        db.ChangeTracker.Clear();
        Assert.Equal(2, await db.SupplierBills.CountAsync(b => b.TenantId == w.Tenant.TenantId && b.BillNumber.StartsWith("OPENING-")));
    }
}
