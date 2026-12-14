using BoutiquePOS.Application.Features.Collections.GetCollections;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class GetCollections_Tests
{
    private static string ConnectionString =>
        Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
        ?? throw new InvalidOperationException("Set ConnectionStrings__DefaultConnection to the boutiquepos_c1 test database.");

    private class TestTenantContext : ITenantContext
    {
        public Guid TenantId { get; set; }
        public string TenantSlug => "test";
        public bool IsResolved => true;
    }

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var opts = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        return new BoutiqueDbContext(opts, new TestTenantContext { TenantId = tenantId });
    }

    private static async Task<Guid> SeedCustomer(BoutiqueDbContext db, Guid tenantId)
    {
        var c = new Customer
        {
            TenantId = tenantId,
            Name = "Test Customer",
            MobileNumber = "9" + Guid.NewGuid().ToString("N").Substring(0, 9),
            IsActive = true,
        };
        db.Customers.Add(c);
        await db.SaveChangesAsync();
        return c.Id;
    }

    private static async Task SeedCollection(BoutiqueDbContext db, Guid tenantId, Guid customerId, decimal amount, DateTime collectedAt)
    {
        db.CustomerCollections.Add(new CustomerCollection
        {
            TenantId = tenantId,
            CustomerId = customerId,
            Amount = amount,
            AppliedAmount = amount,
            UnappliedAmount = 0m,
            PaymentMode = PaymentMode.Cash,
            CollectedAt = collectedAt,
            CollectedByUserId = Guid.NewGuid(),
            CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Get_ReturnsNewestFirst()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        await SeedCollection(db, tenantId, customerId, 100m, DateTime.UtcNow.AddDays(-10));
        await SeedCollection(db, tenantId, customerId, 200m, DateTime.UtcNow.AddDays(-1));

        var handler = new GetCollections_Handler(db);
        var result = await handler.Handle(new GetCollections_Query { CustomerId = customerId }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(2, result.Data!.Count);
        Assert.Equal(200m, result.Data[0].Amount);
        Assert.Equal(100m, result.Data[1].Amount);
    }

    [Fact]
    public async Task Get_UnknownCustomer_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);

        var handler = new GetCollections_Handler(db);
        var result = await handler.Handle(new GetCollections_Query { CustomerId = Guid.NewGuid() }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("Customer not found", result.Error);
    }

    [Fact]
    public async Task Get_EmptyForNewCustomer()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);

        var handler = new GetCollections_Handler(db);
        var result = await handler.Handle(new GetCollections_Query { CustomerId = customerId }, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Data!);
    }
}