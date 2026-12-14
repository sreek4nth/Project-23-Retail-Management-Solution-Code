// C4 final run (09 Dec 2026, Part A / G-08): read-only supplier-bill list.
// A Disputed bill must be listable with the line ids the approval endpoints
// need, and another tenant must not be able to read it.

using BoutiquePOS.Application.Features.SupplierBills;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class GetSupplierBills_Tests
{
    private static string Cs()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        Assert.True(string.Equals("boutiquepos_c1",
            new NpgsqlConnectionStringBuilder(cs).Database, StringComparison.OrdinalIgnoreCase),
            "Integration tests must use boutiquepos_c1.");
        return cs!;
    }

    private static TenantContext Tenant(Guid tid)
    {
        var t = new TenantContext();
        t.SetTenant(tid, "c4-bills-" + tid.ToString("N")[..8]);
        return t;
    }

    private static BoutiqueDbContext Db(string cs, Guid tid) =>
        new(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, Tenant(tid));

    [PostgreSqlC1Fact]
    public async Task ListsDisputedBillWithLineIds_AndIsTenantScoped()
    {
        var cs = Cs();
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var sfx = Guid.NewGuid().ToString("N")[..8];

        await using var db = Db(cs, tenantA);
        await using var tx = await db.Database.BeginTransactionAsync();

        var supplier = new Supplier
        {
            TenantId = tenantA, SupplierCode = "SUP-GB-" + sfx, Name = "GB Supplier " + sfx,
            CreatedByUserId = Guid.NewGuid(),
        };
        var cat = new Category { TenantId = tenantA, Name = "GB-" + sfx };
        var prod = new Product
        {
            TenantId = tenantA, Name = "GB Prod " + sfx, ProductCode = "GB-" + sfx,
            HsnCode = "6109", CategoryId = cat.Id,
        };
        var variant = new ProductVariant
        {
            TenantId = tenantA, ProductId = prod.Id, Sku = "GB-SKU-" + sfx,
            CostPrice = 66m, SellingPrice = 100m,
        };
        var older = new SupplierBill
        {
            TenantId = tenantA, SupplierId = supplier.Id, BillNumber = "GB-1-" + sfx,
            BillDate = DateOnly.FromDateTime(DateTime.UtcNow), ReceivedDate = DateTime.UtcNow,
            State = SupplierBillState.Posted, GrandTotal = 330m, CreatedAt = DateTime.UtcNow.AddMinutes(-5),
        };
        older.Lines.Add(new SupplierBillLineItem
        {
            TenantId = tenantA, SupplierBillId = older.Id, LineNumber = 1, ProductVariantId = variant.Id,
            BilledQuantity = 5m, BilledUnitCost = 66m, LineSubTotal = 330m, LineTotal = 330m,
            MatchState = SupplierBillLineMatchState.Matched,
        });
        var disputed = new SupplierBill
        {
            TenantId = tenantA, SupplierId = supplier.Id, BillNumber = "GB-2-" + sfx,
            BillDate = DateOnly.FromDateTime(DateTime.UtcNow), ReceivedDate = DateTime.UtcNow,
            State = SupplierBillState.Disputed, GrandTotal = 210m, CreatedAt = DateTime.UtcNow,
        };
        var disputedLine = new SupplierBillLineItem
        {
            TenantId = tenantA, SupplierBillId = disputed.Id, LineNumber = 1, ProductVariantId = variant.Id,
            BilledQuantity = 3m, BilledUnitCost = 70m, LineSubTotal = 210m, LineTotal = 210m,
            MatchedQuantity = 3m, MatchedUnitCost = 66m, VarianceQuantity = 0m, VarianceUnitCost = -4m,
            MatchState = SupplierBillLineMatchState.DiscrepancyPendingApproval,
        };
        disputed.Lines.Add(disputedLine);

        db.Suppliers.Add(supplier);
        db.Categories.Add(cat);
        db.Products.Add(prod);
        db.ProductVariants.Add(variant);
        db.SupplierBills.AddRange(older, disputed);
        await db.SaveChangesAsync();

        // Tenant A: both bills, newest first, with line ids and SKU.
        var resultA = await new GetSupplierBills_Handler(db, Tenant(tenantA))
            .Handle(new GetSupplierBills_Query { SupplierId = supplier.Id }, CancellationToken.None);
        Assert.True(resultA.IsSuccess, resultA.Error);
        Assert.Equal(2, resultA.Data!.Count);
        var first = resultA.Data[0];
        Assert.Equal(disputed.BillNumber, first.BillNumber);
        Assert.Equal("Disputed", first.State);
        var line = Assert.Single(first.Lines);
        Assert.Equal(disputedLine.Id, line.SupplierBillLineItemId);
        Assert.Equal("DiscrepancyPendingApproval", line.MatchState);
        Assert.Equal(variant.Sku, line.Sku);
        Assert.Equal(-4m, line.VarianceUnitCost);

        // Tenant B asking for tenant A's supplier: not found, nothing returned.
        var resultB = await new GetSupplierBills_Handler(db, Tenant(tenantB))
            .Handle(new GetSupplierBills_Query { SupplierId = supplier.Id }, CancellationToken.None);
        Assert.False(resultB.IsSuccess);
        Assert.Null(resultB.Data);

        await tx.RollbackAsync();
    }
}
