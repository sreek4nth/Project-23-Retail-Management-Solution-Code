using BoutiquePOS.Application.Features.Estimates;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Estimates;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W2 slice 6a (NR-08, NR-09; check W2-01 first half): estimates are priced by the server with the
// billing rules, keep their priced lines, are edited only from the loaded version, and a copy is a
// new draft linked to its origin - editing the copy never changes the origin.
public class W2_Estimates_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(User u) { UserId = u.Id; Role = u.Role.ToString(); }
        public Guid UserId { get; }
        public string Role { get; }
    }

    [PostgreSqlC1Fact]
    public async Task Estimate_is_priced_by_the_server_copied_without_touching_the_origin_and_edited_by_version()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w2-est-" + tid.ToString("N")[..8]);
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        User NewUser(UserRole role) => new()
        {
            TenantId = tid, Email = $"{role}-{Guid.NewGuid():N}@demo.test".ToLowerInvariant(),
            PasswordHash = "x", FullName = "Demo " + role, Role = role, IsActive = true,
        };
        var owner = NewUser(UserRole.BoutiqueOwner);
        var cashier = NewUser(UserRole.Cashier);
        db.Users.AddRange(owner, cashier);

        var category = new Category { TenantId = tid, Name = "Paints" };
        var emulsionProduct = new Product
        {
            TenantId = tid, CategoryId = category.Id, Name = "Interior emulsion", ProductCode = "EMU",
            HsnCode = "3209", GstRate = 18m, IsTaxInclusive = true, IsActive = true,
        };
        var brushProduct = new Product
        {
            TenantId = tid, CategoryId = category.Id, Name = "Paint brush 4 inch", ProductCode = "BRUSH",
            HsnCode = "9603", GstRate = 18m, IsTaxInclusive = true, IsActive = true,
        };
        var emulsion = new ProductVariant { TenantId = tid, ProductId = emulsionProduct.Id, Sku = "EMU-WHT", CostPrice = 90m, SellingPrice = 120m, IsActive = true };
        var brush = new ProductVariant { TenantId = tid, ProductId = brushProduct.Id, Sku = "BRUSH-4", CostPrice = 150m, SellingPrice = 250m, IsActive = true };
        var ltr = new UnitOfMeasure { TenantId = tid, Code = "LTR", Name = "Litre", DecimalPlaces = 2 };
        var tin = new UnitOfMeasure { TenantId = tid, Code = "TIN", Name = "Tin", DecimalPlaces = 0 };
        db.Categories.Add(category);
        db.Products.AddRange(emulsionProduct, brushProduct);
        db.ProductVariants.AddRange(emulsion, brush);
        db.UnitsOfMeasure.AddRange(ltr, tin);
        db.ProductVariantUnits.AddRange(
            new ProductVariantUnit { TenantId = tid, ProductVariantId = emulsion.Id, UnitOfMeasureId = ltr.Id, Factor = 1m, IsBase = true },
            new ProductVariantUnit { TenantId = tid, ProductVariantId = emulsion.Id, UnitOfMeasureId = tin.Id, Factor = 20m });
        db.VariantRates.Add(new VariantRate { TenantId = tid, ProductVariantId = brush.Id, Slot = 2, Price = 230m });
        await db.SaveChangesAsync();

        var lines = new List<EstimateLineInput>
        {
            new() { ProductVariantId = emulsion.Id, Quantity = 40m, UnitId = tin.Id, EnteredQuantity = 2m },   // 2 TIN
            new() { ProductVariantId = brush.Id, Quantity = 3m, RateSlot = 2 },                               // rate 2
        };

        // A cashier may not choose a rate (DEC-03 default).
        var byCashier = await new SaveEstimate_Handler(db, tenant, new As(cashier)).Handle(new SaveEstimate_Command { Lines = lines }, default);
        Assert.Equal("rate_choice_not_allowed", byCashier.Code);

        var created = await new SaveEstimate_Handler(db, tenant, new As(owner))
            .Handle(new SaveEstimate_Command { CustomerName = "Demo customer", Lines = lines }, default);
        Assert.True(created.IsSuccess, created.Error);
        var est = created.Data!;
        Assert.StartsWith("EST/", est.EstimateNumber);
        Assert.Equal(EstimateStatus.Draft, est.Status);
        Assert.Equal(1, est.Version);
        Assert.Equal(4800m + 690m, est.GrandTotal);                         // 40 x 120 + 3 x 230, tax included
        var tinLine = est.Lines.Single(l => l.Sku == "EMU-WHT");
        Assert.Equal(("TIN", 2m, 120m), (tinLine.EnteredUnitCode, tinLine.EnteredQuantity!.Value, tinLine.UnitPrice));
        Assert.Equal(("Rate 2", 230m), (est.Lines.Single(l => l.Sku == "BRUSH-4").RateName, est.Lines.Single(l => l.Sku == "BRUSH-4").UnitPrice));
        Assert.Equal(0, await db.Sales.CountAsync());                       // no posting

        // Copy: new number, linked to the origin, same priced values.
        db.ChangeTracker.Clear();
        var copied = await new CloneEstimate_Handler(db, tenant, new As(owner)).Handle(new CloneEstimate_Command { EstimateId = est.EstimateId }, default);
        Assert.True(copied.IsSuccess, copied.Error);
        var copy = copied.Data!;
        Assert.NotEqual(est.EstimateNumber, copy.EstimateNumber);
        Assert.Equal(est.EstimateId, copy.OriginEstimateId);
        Assert.Equal(est.EstimateNumber, copy.OriginEstimateNumber);
        Assert.Equal(est.GrandTotal, copy.GrandTotal);

        // Prices change; editing the copy reprices only the copy.
        var rate2 = await db.VariantRates.SingleAsync(r => r.ProductVariantId == brush.Id && r.Slot == 2);
        rate2.Price = 240m;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var stale = await new SaveEstimate_Handler(db, tenant, new As(owner))
            .Handle(new SaveEstimate_Command { EstimateId = copy.EstimateId, ExpectedVersion = 7, Lines = lines }, default);
        Assert.Equal(EstimateErrors.Changed, stale.Code);

        var edited = await new SaveEstimate_Handler(db, tenant, new As(owner)).Handle(new SaveEstimate_Command
        {
            EstimateId = copy.EstimateId, ExpectedVersion = copy.Version,
            Lines = new List<EstimateLineInput> { lines[0], new() { ProductVariantId = brush.Id, Quantity = 4m, RateSlot = 2 } },
        }, default);
        Assert.True(edited.IsSuccess, edited.Error);
        Assert.Equal(2, edited.Data!.Version);
        Assert.Equal(4800m + 960m, edited.Data.GrandTotal);                 // 4 x 240
        // Each line once in the response after an edit (it was listed twice before the fix).
        Assert.Equal(2, edited.Data.Lines.Count);
        Assert.Equal(2, edited.Data.Lines.Select(l => l.LineId).Distinct().Count());

        db.ChangeTracker.Clear();
        var origin = await new GetEstimate_Handler(db, tenant, new As(owner)).Handle(new GetEstimate_Query { EstimateId = est.EstimateId }, default);
        Assert.Equal(est.GrandTotal, origin.Data!.GrandTotal);              // origin untouched
        Assert.Equal(3m, origin.Data.Lines.Single(l => l.Sku == "BRUSH-4").Quantity);
        Assert.Equal(230m, origin.Data.Lines.Single(l => l.Sku == "BRUSH-4").UnitPrice);

        // Cancel the origin; a cancelled estimate cannot be edited, but can still be copied.
        var cancelled = await new CancelEstimate_Handler(db, tenant, new As(owner))
            .Handle(new CancelEstimate_Command { EstimateId = est.EstimateId, ExpectedVersion = 1 }, default);
        Assert.Equal(EstimateStatus.Cancelled, cancelled.Data!.Status);
        db.ChangeTracker.Clear();
        var editCancelled = await new SaveEstimate_Handler(db, tenant, new As(owner))
            .Handle(new SaveEstimate_Command { EstimateId = est.EstimateId, ExpectedVersion = 2, Lines = lines }, default);
        Assert.Equal(EstimateErrors.NotEditable, editCancelled.Code);

        var list = await new ListEstimates_Handler(db, tenant, new As(cashier)).Handle(new ListEstimates_Query(), default);
        Assert.Equal(2, list.Data!.TotalCount);
    }
}
