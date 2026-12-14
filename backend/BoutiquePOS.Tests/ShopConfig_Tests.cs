using BoutiquePOS.Application.Features.ShopConfig.Get;
using BoutiquePOS.Application.Features.ShopConfig.Setup;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class ShopConfig_Tests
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

    private class TestAuditLog : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description,
            Guid? entityId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description,
            Guid? entityId = null) { }
    }

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var opts = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        return new BoutiqueDbContext(opts, new TestTenantContext { TenantId = tenantId });
    }

    [Fact]
    public async Task Get_WithNoRow_ReturnsDefaults()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);

        var handler = new GetShopConfig_Handler(db, new TestTenantContext { TenantId = tenantId });
        var result = await handler.Handle(new GetShopConfig_Query(), CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(Guid.Empty, result.Data!.Id);
        Assert.Equal(new TimeSpan(4, 0, 0), result.Data.BusinessDayCutoffLocal);
        Assert.Equal("Asia/Kolkata", result.Data.TimezoneId);
        Assert.Equal(100.00m, result.Data.CashierCashVarianceLimit);
    }

    [Fact]
    public async Task Get_WithRow_ReturnsStored()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);

        db.ShopConfigurations.Add(new ShopConfiguration
        {
            TenantId = tenantId,
            BusinessDayCutoffLocal = new TimeSpan(6, 30, 0),
            TimezoneId = "Asia/Kolkata",
            CashierCashVarianceLimit = 250.00m,
            CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var handler = new GetShopConfig_Handler(db, new TestTenantContext { TenantId = tenantId });
        var result = await handler.Handle(new GetShopConfig_Query(), CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.NotEqual(Guid.Empty, result.Data!.Id);
        Assert.Equal(new TimeSpan(6, 30, 0), result.Data.BusinessDayCutoffLocal);
        Assert.Equal(250.00m, result.Data.CashierCashVarianceLimit);
    }

    [Fact]
    public async Task Setup_NewConfig_Creates()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var tenant = new TestTenantContext { TenantId = tenantId };

        var handler = new SetupShopConfig_Handler(db, tenant, new TestAuditLog());
        var result = await handler.Handle(new SetupShopConfig_Command
        {
            BusinessDayCutoffLocal = new TimeSpan(3, 0, 0),
            TimezoneId = "Asia/Kolkata",
            CashierCashVarianceLimit = 500.00m,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.NotEqual(Guid.Empty, result.Data!.Id);
        Assert.Equal(new TimeSpan(3, 0, 0), result.Data.BusinessDayCutoffLocal);
        Assert.Equal(500.00m, result.Data.CashierCashVarianceLimit);
    }

    [Fact]
    public async Task Setup_ExistingConfig_Updates()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var tenant = new TestTenantContext { TenantId = tenantId };

        var seed = new ShopConfiguration
        {
            TenantId = tenantId,
            BusinessDayCutoffLocal = new TimeSpan(4, 0, 0),
            TimezoneId = "Asia/Kolkata",
            CashierCashVarianceLimit = 100.00m,
            CreatedAt = DateTime.UtcNow,
        };
        db.ShopConfigurations.Add(seed);
        await db.SaveChangesAsync();
        var originalId = seed.Id;

        var handler = new SetupShopConfig_Handler(db, tenant, new TestAuditLog());
        var result = await handler.Handle(new SetupShopConfig_Command
        {
            BusinessDayCutoffLocal = new TimeSpan(5, 0, 0),
            TimezoneId = "Asia/Kolkata",
            CashierCashVarianceLimit = 300.00m,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(originalId, result.Data!.Id);
        Assert.Equal(new TimeSpan(5, 0, 0), result.Data.BusinessDayCutoffLocal);
        Assert.Equal(300.00m, result.Data.CashierCashVarianceLimit);
    }

    [Fact]
    public void Setup_Validator_InvalidTimezone_Fails()
    {
        var validator = new SetupShopConfig_Validator();
        var cmd = new SetupShopConfig_Command
        {
            BusinessDayCutoffLocal = new TimeSpan(4, 0, 0),
            TimezoneId = "Not/AZone",
            CashierCashVarianceLimit = 100.00m,
        };

        var result = validator.Validate(cmd);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(cmd.TimezoneId));
    }

    [Fact]
    public void Setup_Validator_InvalidCutoff_Fails()
    {
        var validator = new SetupShopConfig_Validator();
        var cmd = new SetupShopConfig_Command
        {
            BusinessDayCutoffLocal = new TimeSpan(4, 0, 30),
            TimezoneId = "Asia/Kolkata",
            CashierCashVarianceLimit = 100.00m,
        };

        var result = validator.Validate(cmd);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(cmd.BusinessDayCutoffLocal));
    }
}