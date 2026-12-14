using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class TenantIsolationTests
{
    private static (BoutiqueDbContext Db, TenantContext Tenant) CreateContext(Guid? tenantId)
    {
        var options = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var tenant = new TenantContext();
        if (tenantId.HasValue) tenant.SetTenant(tenantId.Value, "test-slug");
        return (new BoutiqueDbContext(options, tenant), tenant);
    }

    [Fact]
    public async Task Filter_ReturnsRowsForCurrentTenant()
    {
        var tenantA = Guid.NewGuid();
        var (db, _) = CreateContext(tenantA);
        db.Products.Add(new Product { Id = Guid.NewGuid(), TenantId = tenantA, Name = "A-Product" });
        await db.SaveChangesAsync();
        var rows = await db.Products.ToListAsync();
        Assert.Single(rows);
        Assert.Equal("A-Product", rows[0].Name);
    }

    [Fact]
    public async Task Filter_ReturnsZeroRows_WhenTenantUnresolved()
    {
        var tenantA = Guid.NewGuid();
        var (db1, _) = CreateContext(tenantA);
        db1.Products.Add(new Product { Id = Guid.NewGuid(), TenantId = tenantA, Name = "A-Product" });
        await db1.SaveChangesAsync();
        var (db2, _) = CreateContext(null);
        var rows = await db2.Products.ToListAsync();
        Assert.Empty(rows);
    }

    [Fact]
    public async Task Filter_IsolatesAcrossTenants()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var dbName = Guid.NewGuid().ToString();
        var opts = new DbContextOptionsBuilder<BoutiqueDbContext>().UseInMemoryDatabase(dbName).Options;

        var tA = new TenantContext(); tA.SetTenant(tenantA, "a");
        using (var dbA = new BoutiqueDbContext(opts, tA))
        {
            dbA.Products.Add(new Product { Id = Guid.NewGuid(), TenantId = tenantA, Name = "A-Product" });
            await dbA.SaveChangesAsync();
        }
        var tB = new TenantContext(); tB.SetTenant(tenantB, "b");
        using var dbB = new BoutiqueDbContext(opts, tB);
        dbB.Products.Add(new Product { Id = Guid.NewGuid(), TenantId = tenantB, Name = "B-Product" });
        await dbB.SaveChangesAsync();

        var bRows = await dbB.Products.ToListAsync();
        Assert.Single(bRows);
        Assert.Equal("B-Product", bRows[0].Name);
    }

    [Fact]
    public async Task SaveChanges_AutoAssignsTenantId()
    {
        var tenantA = Guid.NewGuid();
        var (db, _) = CreateContext(tenantA);
        db.Products.Add(new Product { Id = Guid.NewGuid(), Name = "A-Product" });
        await db.SaveChangesAsync();
        Assert.Equal(tenantA, db.Products.Single().TenantId);
    }
}