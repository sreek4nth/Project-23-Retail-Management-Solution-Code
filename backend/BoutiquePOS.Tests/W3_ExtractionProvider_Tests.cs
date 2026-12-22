using BoutiquePOS.Application.Common.Documents;
using BoutiquePOS.Application.Features.SupplierDocuments;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Documents;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Documents;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W3 slice 9 (NR-13, NR-22; DOC-07..11, DOC-16, DOC-17; ENG-11; OPS-10; check W3-06): the optional outside
// reading provider. Default OFF; no real adapter exists in this build. Everything here uses a FAKE
// adapter (a test double): its results are simulated and are not proof of any live provider capability.
// The "secret" is a synthetic string that exists only inside the test.
public class W3_ExtractionProvider_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private const string Secret = "synthetic-test-secret-0123456789abcdef";   // not a real key

    /// <summary>Test double: answers with a fixed synthetic draft, or fails / waits when told to.</summary>
    private sealed class FakeProvider : IExtractionProvider
    {
        public string Code => "fake-test-double";
        public string DisplayName => "Fake provider (test double)";
        public IReadOnlyList<string> Models { get; } = new[] { "fake-model-a", "fake-model-b" };
        public bool IsTestDouble => true;
        public int Probes { get; private set; }
        public int Extracts { get; private set; }
        public string? FailWith { get; set; }
        public TimeSpan Delay { get; set; } = TimeSpan.Zero;
        public string? SeenCredential { get; private set; }

        public Task<ProviderResult> ProbeAsync(ProviderCall call, CancellationToken ct)
        {
            Probes++;
            SeenCredential = call.Credential;
            return Task.FromResult(FailWith is null ? new ProviderResult { Success = true } : ProviderResult.Failed(FailWith));
        }

        public async Task<ProviderResult> ExtractAsync(ProviderCall call, byte[] file, string contentType, CancellationToken ct)
        {
            Extracts++;
            if (Delay > TimeSpan.Zero) await Task.Delay(Delay, ct);
            if (FailWith is not null) return ProviderResult.Failed(FailWith);
            return new ProviderResult
            {
                Success = true, InputUnits = 1, OutputUnits = 120,
                Draft = new SupplierDocumentDraft
                {
                    BillNumber = "SPD/2001", BillDate = new DateOnly(2026, 12, 20), FreightAmount = 20.00m, PrintedTotal = 1436.00m,
                    Lines = new List<SupplierDocumentDraftLine>
                    {
                        new() { SupplierItemText = "EMULSION WHITE 4LTR", ProductVariantId = Guid.NewGuid(), Quantity = 10, UnitCost = 100.00m, TaxRate = 18m, TaxAmount = 180.00m },
                        new() { SupplierItemText = "PUTTY 1KG", Quantity = 5, UnitCost = 40.00m, TaxRate = 18m, TaxAmount = 36.00m },
                    },
                    UncertainFields = new List<string> { "lines[1].unitCost" },
                },
            };
        }
    }

    private sealed class Secrets : ICredentialResolver
    {
        public Dictionary<string, string> Values { get; } = new();
        public string? Resolve(string reference) => Values.TryGetValue(reference, out var v) ? v : null;
    }

    private sealed class Allow : IProviderAllowList
    {
        private readonly HashSet<string> _codes;
        public Allow(params string[] codes) => _codes = codes.ToHashSet();
        public bool IsAllowed(string adapterCode) => _codes.Contains(adapterCode);
    }

    private sealed record Seeded(TenantContext Tenant, As Owner, Guid SupplierId, Guid EmulsionId);

    private sealed class World
    {
        public required BoutiqueDbContext Db { get; init; }
        public required Seeded S { get; init; }
        public FakeProvider Fake { get; } = new();
        public Secrets Secrets { get; } = new();
        public IProviderAllowList AllowList { get; set; } = new Allow("fake-test-double");
        public IExtractionProvider[] Adapters => new IExtractionProvider[] { Fake };

        public async Task<ProviderSettingsDto> SaveAsync(Action<SaveProviderSettings_Command>? change = null, bool expectOk = true)
        {
            Db.ChangeTracker.Clear();
            var version = (await Overview()).Settings.Version;
            var c = new SaveProviderSettings_Command
            {
                ExpectedVersion = version, AdapterCode = "fake-test-double", Model = "fake-model-a", CredentialReference = "env:P23_FAKE_PROVIDER",
                MonthlyCallLimit = 5, MonthlyCostLimit = 100m, EstimatedCostPerCall = 10m, TimeoutSeconds = 5,
            };
            change?.Invoke(c);
            Db.ChangeTracker.Clear();
            var r = await new SaveProviderSettings_Handler(Db, S.Tenant, S.Owner, Adapters, AllowList).Handle(c, default);
            if (expectOk) Assert.True(r.IsSuccess, r.Error);
            Db.ChangeTracker.Clear();
            return r.Data!;
        }

        public async Task<ProviderOverview> Overview()
        {
            Db.ChangeTracker.Clear();
            var r = await new GetProviderOverview_Handler(Db, S.Tenant, S.Owner, Adapters, AllowList).Handle(new GetProviderOverview_Query(), default);
            Db.ChangeTracker.Clear();
            return r.Data!;
        }

        public async Task<BoutiquePOS.Application.Common.Result<ProviderSettingsDto>> ProbeAsync()
        {
            Db.ChangeTracker.Clear();
            var r = await new ProbeProvider_Handler(Db, S.Tenant, S.Owner, Adapters, AllowList, Secrets).Handle(new ProbeProvider_Command(), default);
            Db.ChangeTracker.Clear();
            return r;
        }

        public async Task<BoutiquePOS.Application.Common.Result<ProviderSettingsDto>> EnableAsync(bool on = true)
        {
            Db.ChangeTracker.Clear();
            var r = await new SetProviderEnabled_Handler(Db, S.Tenant, S.Owner, Adapters, AllowList, Secrets).Handle(new SetProviderEnabled_Command { Enabled = on }, default);
            Db.ChangeTracker.Clear();
            return r;
        }

        public async Task<BoutiquePOS.Application.Common.Result<SupplierDocument_Response>> ReadAsync(Guid documentId)
        {
            Db.ChangeTracker.Clear();
            var r = await new ReadWithProvider_Handler(Db, S.Tenant, S.Owner, Adapters, AllowList, Secrets).Handle(new ReadWithProvider_Command { DocumentId = documentId }, default);
            Db.ChangeTracker.Clear();
            return r;
        }

        public async Task<Guid> DocumentAsync(string marker)
        {
            Db.ChangeTracker.Clear();
            var bytes = System.Text.Encoding.Latin1.GetBytes("%PDF-1.4\n% synthetic " + marker + "\n%%EOF");
            var doc = (await new TakeInSupplierDocument_Handler(Db, S.Tenant, S.Owner, new PdfPigTextReader(), new NoOcr())
                .Handle(new TakeInSupplierDocument_Command { FileName = marker + ".pdf", Content = bytes }, default)).Data!;
            Db.ChangeTracker.Clear();
            var saved = await new SaveSupplierDocumentDraft_Handler(Db, S.Tenant, S.Owner).Handle(new SaveSupplierDocumentDraft_Command
            {
                DocumentId = doc.DocumentId, ExpectedVersion = doc.DraftVersion, Draft = new SupplierDocumentDraft { SupplierId = S.SupplierId },
            }, default);
            Assert.True(saved.IsSuccess, saved.Error);
            Db.ChangeTracker.Clear();
            return doc.DocumentId;
        }

        /// <summary>Saved, tested and switched on, the way an owner would do it.</summary>
        public async Task ReadyAsync()
        {
            Secrets.Values["env:P23_FAKE_PROVIDER"] = Secret;
            await SaveAsync();
            Assert.True((await ProbeAsync()).IsSuccess);
            Assert.True((await EnableAsync()).IsSuccess);
        }
    }

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    private static async Task<World> WorldAsync(string label)
    {
        var options = Options();
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, label + "-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), "BoutiqueOwner");
        var db = new BoutiqueDbContext(options, tenant);
        db.Users.Add(new User { Id = owner.UserId, TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true });
        var supplier = new Supplier { TenantId = tid, SupplierCode = "SUP-W3-9", Name = "Synthetic Paint Distributors", IsActive = true, CreatedByUserId = owner.UserId };
        var category = new Category { TenantId = tid, Name = "Paints" };
        var product = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic emulsion 4L", ProductCode = "SEMU", HsnCode = "3209", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var variant = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "SEMU-4L", CostPrice = 100m, SellingPrice = 160m, IsActive = true };
        db.Suppliers.Add(supplier);
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.SupplierItemAliases.Add(new SupplierItemAlias { TenantId = tid, SupplierId = supplier.Id, SupplierItemText = "EMULSION WHITE 4LTR", ProductVariantId = variant.Id, Source = "Manual", CreatedByUserId = owner.UserId });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return new World { Db = db, S = new Seeded(tenant, owner, supplier.Id, variant.Id) };
    }

    // ── No database ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Only_a_reference_to_a_server_secret_is_accepted_and_errors_are_redacted()
    {
        Assert.True(CredentialReference.IsValid("env:P23_PROVIDER_KEY"));
        Assert.False(CredentialReference.IsValid("sk-live-0123456789abcdefghijklmnop"));   // a pasted key
        Assert.False(CredentialReference.IsValid("env:lower_case"));
        Assert.False(CredentialReference.IsValid("file:/etc/passwd"));
        var redacted = CredentialReference.Redact("401 for key " + Secret + " and token abcdefghijklmnopqrstuvwxyz0123", Secret);
        Assert.DoesNotContain(Secret, redacted);
        Assert.DoesNotContain("abcdefghijklmnopqrstuvwxyz0123", redacted);
    }

    [Fact]
    public void The_server_allows_no_adapter_unless_configured()
    {
        var none = new ConfigurationProviderAllowList(new ConfigurationBuilder().Build());
        Assert.False(none.IsAllowed("fake-test-double"));
        var some = new ConfigurationProviderAllowList(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ExtractionProviders:Allowed"] = "fake-test-double, Bad Code" }).Build());
        Assert.True(some.IsAllowed("fake-test-double"));
        Assert.False(some.IsAllowed("Bad Code"));
    }

    // ── With the database ────────────────────────────────────────────────────────────────────

    [PostgreSqlC1Fact]
    public async Task It_is_off_by_default_and_no_call_is_made()
    {
        var w = await WorldAsync("w3-prov-off");
        await using var _ = w.Db;
        var production = new W3Production(w);   // as in this build: no adapter registered, none allowed
        var overview = await production.OverviewAsync();
        Assert.False(overview.Settings.IsEnabled);
        Assert.Empty(overview.Adapters);
        Assert.Contains("No outside reading provider is installed", overview.Note);

        var doc = await w.DocumentAsync("off");
        var read = await w.ReadAsync(doc);
        Assert.Equal(ProviderErrors.Off, read.Code);
        Assert.Equal(0, w.Fake.Extracts);
        var usage = (await w.Overview()).RecentUsage.Single();
        Assert.Equal(("Extract", "Refused"), (usage.Kind, usage.Outcome));
        // Manual entry still works with the provider off (the draft was saved above).
        Assert.Equal(2, (await w.Db.SupplierDocuments.AsNoTracking().SingleAsync()).DraftVersion);
    }

    private sealed class W3Production
    {
        private readonly World _w;
        public W3Production(World w) => _w = w;
        public async Task<ProviderOverview> OverviewAsync() =>
            (await new GetProviderOverview_Handler(_w.Db, _w.S.Tenant, _w.S.Owner, Array.Empty<IExtractionProvider>(),
                new ConfigurationProviderAllowList(new ConfigurationBuilder().Build())).Handle(new GetProviderOverview_Query(), default)).Data!;
    }

    [PostgreSqlC1Fact]
    public async Task Activation_is_refused_until_allowed_tested_and_limited()
    {
        var w = await WorldAsync("w3-prov-enable");
        await using var _ = w.Db;

        // Not allowed by the server: cannot even be saved.
        w.AllowList = new Allow();
        var notAllowed = await w.SaveAsync(expectOk: false);
        Assert.Null(notAllowed);
        w.AllowList = new Allow("fake-test-double");

        // A pasted key instead of a reference is refused.
        Assert.Null(await w.SaveAsync(c => c.CredentialReference = Secret, expectOk: false));

        await w.SaveAsync(c => { c.MonthlyCallLimit = 0; c.MonthlyCostLimit = 0m; });
        Assert.Contains("does not point to a secret", (await w.EnableAsync()).Error);            // secret missing
        Assert.Contains("does not point to a secret", (await w.ProbeAsync()).Error);
        Assert.Equal(0, w.Fake.Probes);
        w.Secrets.Values["env:P23_FAKE_PROVIDER"] = Secret;
        Assert.Contains("limit", (await w.EnableAsync()).Error);                                  // limits not set
        await w.SaveAsync();                                                                     // limits set
        Assert.Contains("connection test", (await w.EnableAsync()).Error);                       // not tested yet
        var probed = await w.ProbeAsync();
        Assert.True(probed.IsSuccess, probed.Error);
        Assert.Equal(Secret, w.Fake.SeenCredential);                                             // resolved only for the call
        var on = await w.EnableAsync();
        Assert.True(on.IsSuccess, on.Error);
        Assert.True(on.Data!.IsEnabled);

        // Changing the model switches it off and needs a new test.
        var changed = await w.SaveAsync(c => c.Model = "fake-model-b");
        Assert.Equal((false, false), (changed.IsEnabled, changed.ConnectionTestPassed));

        var overview = await w.Overview();
        Assert.DoesNotContain(overview.RecentUsage, u => (u.Error ?? "").Contains(Secret));
        Assert.All(overview.RecentUsage, u => Assert.True(u.IsTestDouble || u.Outcome == "Refused"));
        var stored = await w.Db.ExtractionProviderSettings.AsNoTracking().SingleAsync();
        Assert.Equal("env:P23_FAKE_PROVIDER", stored.CredentialReference);                       // only the reference is stored
    }

    [PostgreSqlC1Fact]
    public async Task A_provider_read_makes_a_new_draft_for_review_and_is_logged_and_capped()
    {
        var w = await WorldAsync("w3-prov-read");
        await using var _ = w.Db;
        await w.ReadyAsync();
        await w.SaveAsync(c => { c.MonthlyCallLimit = 5; c.MonthlyCostLimit = 15m; c.EstimatedCostPerCall = 10m; });
        Assert.True((await w.Overview()).Settings.IsEnabled);

        var doc = await w.DocumentAsync("read");
        var read = await w.ReadAsync(doc);
        Assert.True(read.IsSuccess, read.Error);
        var d = read.Data!;
        Assert.Equal(("ReviewRequired", "Provider", 3), (d.Status, d.ExtractionMethod, d.DraftVersion));
        Assert.Equal(w.S.EmulsionId, d.Draft.Lines[0].ProductVariantId);   // from the supplier's alias, not from the provider
        Assert.Null(d.Draft.Lines[1].ProductVariantId);
        Assert.Contains("lines[1].unitCost", d.Draft.UncertainFields);
        Assert.Contains(d.Events, e => e.Event == "ProviderRead" && e.Message!.Contains("test double"));
        Assert.Equal(0, await w.Db.InventoryLedger.AsNoTracking().CountAsync());     // never posts
        Assert.Equal(0, await w.Db.SupplierBills.AsNoTracking().CountAsync());

        var overview = await w.Overview();
        Assert.Equal((1, 10m), (overview.CallsThisMonth, overview.EstimatedCostThisMonth));
        var usage = overview.RecentUsage.First(u => u.Kind == "Extract");
        Assert.Equal(("Succeeded", 1, 120, true), (usage.Outcome, usage.InputUnits, usage.OutputUnits, usage.IsTestDouble));

        // The cost cap (15.00) stops the second call before the provider is asked.
        var second = await w.ReadAsync(doc);
        Assert.Equal(ProviderErrors.Limit, second.Code);
        Assert.Equal(1, w.Fake.Extracts);
    }

    [PostgreSqlC1Fact]
    public async Task Failures_timeouts_and_scope_are_handled_and_redacted()
    {
        var w = await WorldAsync("w3-prov-fail");
        await using var _ = w.Db;
        await w.ReadyAsync();
        var doc = await w.DocumentAsync("fail");

        w.Fake.FailWith = "401 unauthorized for key " + Secret;
        var failed = await w.ReadAsync(doc);
        Assert.Equal(ProviderErrors.Failed, failed.Code);
        Assert.DoesNotContain(Secret, failed.Error);
        var logged = (await w.Overview()).RecentUsage.First();
        Assert.Equal("Failed", logged.Outcome);
        Assert.DoesNotContain(Secret, logged.Error);
        Assert.Equal(2, (await w.Db.SupplierDocuments.AsNoTracking().SingleAsync()).DraftVersion);   // draft unchanged

        w.Fake.FailWith = null;
        w.Fake.Delay = TimeSpan.FromSeconds(30);   // longer than the 5 second limit
        var slow = await w.ReadAsync(doc);
        Assert.Equal(ProviderErrors.Failed, slow.Code);
        Assert.Contains("No answer within 5 seconds", slow.Error);
        w.Fake.Delay = TimeSpan.Zero;

        // Switched on only for another supplier: refused for this one.
        await w.SaveAsync(c => c.AllowedSupplierIds = new List<Guid> { Guid.NewGuid() });
        var outOfScope = await w.ReadAsync(doc);
        Assert.Equal(ProviderErrors.NotAllowed, outOfScope.Code);
        Assert.Contains("not switched on for this supplier", outOfScope.Error);
    }
}
