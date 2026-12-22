using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.SupplierPayments;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BoutiquePOS.Tests;

public class RecordSupplierPayment_Tests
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

    private class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; set; }
        public Guid TenantId { get; set; }
        public string Email => "test@test";
        public string Role => "BoutiqueOwner";
    }

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var opts = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        return new BoutiqueDbContext(opts, new TestTenantContext { TenantId = tenantId });
    }

    private static async Task<Guid> SeedSupplier(BoutiqueDbContext db, Guid tenantId)
    {
        var supplier = new Supplier
        {
            TenantId = tenantId,
            SupplierCode = "SUP-" + Guid.NewGuid().ToString("N").Substring(0, 8),
            Name = "Test Supplier", IsActive = true, SupplierType = SupplierType.General,
            CreatedAt = DateTime.UtcNow,
        };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();
        // W4 slice 3 (G-19): a supplier can only be paid what is owed, so each test starts with a posted bill of 1000.
        await W4_TestPayables.PostedBillAsync(db, tenantId, supplier.Id, 1000m, Guid.NewGuid());
        return supplier.Id;
    }

    private static IMediator NewMediator(BoutiqueDbContext db, Guid tenantId, Guid userId)
    {
        TestShifts.EnsureOpenAsync(db, tenantId, userId).GetAwaiter().GetResult(); // C4 P0-6
        var services = new ServiceCollection();
        services.AddSingleton<IAppDbContext>(db);
        services.AddSingleton<ITenantContext>(new TestTenantContext { TenantId = tenantId });
        services.AddSingleton<ICurrentUserContext>(new TestUserContext { UserId = userId, TenantId = tenantId });
        services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblyContaining<RecordSupplierPayment_Handler>());
        return services.BuildServiceProvider().GetRequiredService<IMediator>();
    }

    [Fact]
    public async Task SinglePayment_ReducesBalance()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var supplierId = await SeedSupplier(db, tenantId);

        var mediator = NewMediator(db, tenantId, userId);
        var result = await mediator.Send(new RecordSupplierPayment_Command
        {
            SupplierId = supplierId,
            PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Amount = 100m,
            PaymentMode = PaymentMode.Cash,
        });

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(100m, result.Data!.Amount);
        Assert.Equal(900m, result.Data.SupplierBalanceAfter);   // W4 slice 3: bill 1000 - payment 100

        var ledger = await db.SupplierLedgers.IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId && l.MovementType == SupplierLedgerMovementType.PaymentPosted).ToListAsync();
        Assert.Single(ledger);
        Assert.Equal(-100m, ledger[0].AmountDelta);

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task TwoPayments_Compound()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var supplierId = await SeedSupplier(db, tenantId);

        var mediator = NewMediator(db, tenantId, userId);
        await mediator.Send(new RecordSupplierPayment_Command
        {
            SupplierId = supplierId,
            PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Amount = 100m,
            PaymentMode = PaymentMode.Cash,
        });
        var second = await mediator.Send(new RecordSupplierPayment_Command
        {
            SupplierId = supplierId,
            PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Amount = 50m,
            PaymentMode = PaymentMode.UPI,
        });

        Assert.True(second.IsSuccess, second.Error);
        Assert.Equal(850m, second.Data!.SupplierBalanceAfter);   // W4 slice 3: bill 1000 - 150

        var sum = await db.SupplierLedgers.IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId && l.SupplierId == supplierId)
            .SumAsync(l => l.AmountDelta);
        Assert.Equal(850m, sum);

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task ZeroAmount_Rejected()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var supplierId = await SeedSupplier(db, tenantId);

        var mediator = NewMediator(db, tenantId, userId);
        var result = await mediator.Send(new RecordSupplierPayment_Command
        {
            SupplierId = supplierId,
            PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Amount = 0m,
            PaymentMode = PaymentMode.Cash,
        });

        Assert.False(result.IsSuccess);
        Assert.Contains("greater than zero", result.Error);

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task UnknownSupplier_Rejected()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();

        var mediator = NewMediator(db, tenantId, userId);
        var result = await mediator.Send(new RecordSupplierPayment_Command
        {
            SupplierId = Guid.NewGuid(),
            PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Amount = 100m,
            PaymentMode = PaymentMode.Cash,
        });

        Assert.False(result.IsSuccess);
        Assert.Contains("not found", result.Error);

        await tx.RollbackAsync();
    }

    // C4 final run (09 Dec 2026, Part A.5.2 / G-11): the same payment sent twice
    // with the same Idempotency-Key must record ONE payment and replay the first
    // response; the same key with a different request is refused.
    [Fact]
    public async Task SameIdempotencyKey_RecordsOnce_ReplaysResponse_AndRejectsDifferentRequest()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var supplierId = await SeedSupplier(db, tenantId);
        var mediator = NewMediator(db, tenantId, userId);
        var key = Guid.NewGuid().ToString();

        RecordSupplierPayment_Command Cmd(decimal amount) => new()
        {
            SupplierId = supplierId,
            PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Amount = amount,
            PaymentMode = PaymentMode.UPI,
            Reference = "DUP-TEST",
            OperationKey = key,
        };

        var first = await mediator.Send(Cmd(7m));
        Assert.True(first.IsSuccess, first.Error);
        Assert.False(first.Data!.IsReplay);

        var retry = await mediator.Send(Cmd(7m));
        Assert.True(retry.IsSuccess, retry.Error);
        Assert.True(retry.Data!.IsReplay);
        Assert.Equal(first.Data.SupplierPaymentId, retry.Data.SupplierPaymentId);
        Assert.Equal(first.Data.SupplierBalanceAfter, retry.Data.SupplierBalanceAfter);

        var changed = await mediator.Send(Cmd(8m));
        Assert.False(changed.IsSuccess);
        Assert.Equal("operation_key_conflict", changed.Code);

        Assert.Equal(1, await db.SupplierPayments.IgnoreQueryFilters()
            .CountAsync(p => p.TenantId == tenantId));
        Assert.Equal(1, await db.SupplierLedgers.IgnoreQueryFilters()
            .CountAsync(l => l.TenantId == tenantId && l.MovementType == SupplierLedgerMovementType.PaymentPosted));
        Assert.Equal(993m, await db.SupplierLedgers.IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId).SumAsync(l => l.AmountDelta));   // W4 slice 3: bill 1000 - 7

        await tx.RollbackAsync();
    }

    // Without a key the behaviour is unchanged (two requests, two payments) - the
    // key is optional, as for exchanges; the UI always sends one.
    [Fact]
    public async Task NoIdempotencyKey_BehaviourUnchanged_TwoRequestsTwoPayments()
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var supplierId = await SeedSupplier(db, tenantId);
        var mediator = NewMediator(db, tenantId, userId);

        for (var i = 0; i < 2; i++)
        {
            var r = await mediator.Send(new RecordSupplierPayment_Command
            {
                SupplierId = supplierId,
                PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow),
                Amount = 7m,
                PaymentMode = PaymentMode.UPI,
            });
            Assert.True(r.IsSuccess, r.Error);
        }

        Assert.Equal(2, await db.SupplierPayments.IgnoreQueryFilters()
            .CountAsync(p => p.TenantId == tenantId));

        await tx.RollbackAsync();
    }

    // C4 final run (F.5.1): zero or negative amounts are refused by the server with a
    // readable message and write nothing (the UI also disables the button).
    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task ZeroOrNegativeAmount_Refused_NothingWritten(int amount)
    {
        var tenantId = Guid.NewGuid();
        var db = NewDb(tenantId);
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var supplierId = await SeedSupplier(db, tenantId);

        var result = await NewMediator(db, tenantId, Guid.NewGuid()).Send(new RecordSupplierPayment_Command
        {
            SupplierId = supplierId,
            PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Amount = amount,
            PaymentMode = PaymentMode.UPI,
            Reference = "F51",
        });

        Assert.False(result.IsSuccess);
        Assert.Equal("Payment amount must be greater than zero.", result.Error);
        Assert.False(await db.SupplierLedgers.IgnoreQueryFilters().AnyAsync(l => l.TenantId == tenantId && l.MovementType == SupplierLedgerMovementType.PaymentPosted));
        await tx.RollbackAsync();
    }
}
