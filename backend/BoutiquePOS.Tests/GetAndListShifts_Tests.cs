using BoutiquePOS.Application.Features.Reconciliation.Daily;
using BoutiquePOS.Application.Features.Shifts.Close;
using BoutiquePOS.Application.Features.Shifts.Get;
using BoutiquePOS.Application.Features.Shifts.List;
using BoutiquePOS.Application.Features.Shifts.RecordCashMovement;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class GetAndListShifts_Tests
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
        public string Role { get; set; } = "Cashier";
    }

    private class TestAuditLog : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description,
            Guid? entityId = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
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

    private static async Task<Guid> SeedCashier(BoutiqueDbContext db, Guid tenantId, string name = "Test Cashier")
    {
        var user = new User
        {
            TenantId = tenantId,
            Email = $"cashier-{Guid.NewGuid():N}@example.com",
            PasswordHash = "x",
            FullName = name,
            Role = UserRole.Cashier,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    private static async Task<Shift> SeedOpenShift(BoutiqueDbContext db, Guid tenantId, Guid cashierId, decimal openingFloat = 500m)
    {
        var shift = new Shift
        {
            TenantId = tenantId,
            StoreId = Guid.NewGuid(),
            CashierUserId = cashierId,
            OpenedByUserId = cashierId,
            OpenedAt = DateTime.UtcNow,
            BusinessDate = DateOnly.FromDateTime(DateTime.UtcNow),
            OpeningFloat = openingFloat,
            Status = ShiftStatus.Open,
            CreatedAt = DateTime.UtcNow,
        };
        db.Shifts.Add(shift);
        await db.SaveChangesAsync();
        return shift;
    }

    [Fact]
    public async Task GetShift_OpenShift_ReturnsDerivedExpectedCashAndMovements()
    {
        var tenantId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId, "John Cashier");
        var shift = await SeedOpenShift(db, tenantId, cashierId, 500m);

        var tenant = new TestTenantContext { TenantId = tenantId };
        var cashierContext = new TestUserContext { UserId = cashierId, Role = "Cashier" };

        var movementHandler = new RecordCashMovement_Handler(
            db, tenant, cashierContext, new TestAuditLog());

        await movementHandler.Handle(new RecordCashMovement_Command
        {
            ShiftId = shift.Id,
            Type = CashMovementType.PaidIn,
            Reason = CashMovementReason.FloatAdjustment,
            Amount = 100m,
        }, CancellationToken.None);

        await movementHandler.Handle(new RecordCashMovement_Command
        {
            ShiftId = shift.Id,
            Type = CashMovementType.PaidOut,
            Reason = CashMovementReason.PettyExpense,
            Amount = 40m,
        }, CancellationToken.None);

        var getHandler = new GetShift_Handler(
            db, tenant, cashierContext, new DailyReconciliationService(db, tenant));

        var res = await getHandler.Handle(new GetShift_Query { ShiftId = shift.Id }, CancellationToken.None);

        Assert.True(res.IsSuccess);
        Assert.Equal(ShiftStatus.Open, res.Data.Status);
        Assert.Equal("John Cashier", res.Data.CashierName);
        Assert.Equal(500m, res.Data.OpeningFloat);
        Assert.Equal(560m, res.Data.ExpectedCash); // 500 + 100 - 40
        Assert.Equal(2, res.Data.CashMovements.Count);
        Assert.Null(res.Data.CurrentClose);
    }

    [Fact]
    public async Task GetShift_ClosedShift_ReturnsCloseDetails()
    {
        var tenantId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId, 500m);

        var tenant = new TestTenantContext { TenantId = tenantId };
        var cashierContext = new TestUserContext { UserId = cashierId, Role = "Cashier" };

        var closeHandler = new CloseShift_Handler(
            db, tenant, cashierContext, new TestAuditLog(), new DailyReconciliationService(db, tenant));

        var closeRes = await closeHandler.Handle(new CloseShift_Command
        {
            ShiftId = shift.Id,
            CountedCash = 500m,
        }, CancellationToken.None);
        Assert.True(closeRes.IsSuccess);

        var getHandler = new GetShift_Handler(
            db, tenant, cashierContext, new DailyReconciliationService(db, tenant));

        var res = await getHandler.Handle(new GetShift_Query { ShiftId = shift.Id }, CancellationToken.None);

        Assert.True(res.IsSuccess);
        Assert.Equal(ShiftStatus.Closed, res.Data.Status);
        Assert.NotNull(res.Data.CurrentClose);
        Assert.Equal(1, res.Data.CurrentClose.Version);
        Assert.Equal(500m, res.Data.CurrentClose.CountedCash);
        Assert.Equal(0m, res.Data.CurrentClose.Variance);
    }

    [Fact]
    public async Task GetShift_CashierCannotInspectOtherCashierShift()
    {
        var tenantId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashier1 = await SeedCashier(db, tenantId, "Cashier 1");
        var cashier2 = await SeedCashier(db, tenantId, "Cashier 2");
        var shift2 = await SeedOpenShift(db, tenantId, cashier2, 500m);

        var tenant = new TestTenantContext { TenantId = tenantId };
        var cashier1Context = new TestUserContext { UserId = cashier1, Role = "Cashier" };

        var getHandler = new GetShift_Handler(
            db, tenant, cashier1Context, new DailyReconciliationService(db, tenant));

        var res = await getHandler.Handle(new GetShift_Query { ShiftId = shift2.Id }, CancellationToken.None);

        Assert.False(res.IsSuccess);
        Assert.Equal("Unauthorized to view this shift.", res.Error);
    }

    [Fact]
    public async Task GetShift_ManagerCanInspectAnyShift()
    {
        var tenantId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId, "Target Cashier");
        var shift = await SeedOpenShift(db, tenantId, cashierId, 500m);

        var managerId = Guid.NewGuid();
        var tenant = new TestTenantContext { TenantId = tenantId };
        var managerContext = new TestUserContext { UserId = managerId, Role = "StoreManager" };

        var getHandler = new GetShift_Handler(
            db, tenant, managerContext, new DailyReconciliationService(db, tenant));

        var res = await getHandler.Handle(new GetShift_Query { ShiftId = shift.Id }, CancellationToken.None);

        Assert.True(res.IsSuccess);
        Assert.Equal("Target Cashier", res.Data.CashierName);
    }

    [Fact]
    public async Task ListShifts_CashierSeesOnlyOwnShifts()
    {
        var tenantId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashier1 = await SeedCashier(db, tenantId, "Cashier 1");
        var cashier2 = await SeedCashier(db, tenantId, "Cashier 2");

        var shift1 = await SeedOpenShift(db, tenantId, cashier1, 300m);
        var shift2 = await SeedOpenShift(db, tenantId, cashier2, 400m);

        var tenant = new TestTenantContext { TenantId = tenantId };
        var cashier1Context = new TestUserContext { UserId = cashier1, Role = "Cashier" };

        var listHandler = new ListShifts_Handler(db, tenant, cashier1Context);
        var res = await listHandler.Handle(new ListShifts_Query(), CancellationToken.None);

        Assert.True(res.IsSuccess);
        Assert.Single(res.Data.Items);
        Assert.Equal(shift1.Id, res.Data.Items[0].Id);
        Assert.Equal("Cashier 1", res.Data.Items[0].CashierName);
    }

    [Fact]
    public async Task ListShifts_ManagerCanFilterByStatusAndPaginate()
    {
        var tenantId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashier = await SeedCashier(db, tenantId, "Cashier");

        // C4 P0-6: one open shift per cashier, so the shift to close is seeded and
        // closed before the cashier's current open shift is seeded.
        var shiftToClose = new Shift
        {
            TenantId = tenantId,
            StoreId = Guid.NewGuid(),
            CashierUserId = cashier,
            OpenedByUserId = cashier,
            OpenedAt = DateTime.UtcNow.AddHours(-3),
            BusinessDate = DateOnly.FromDateTime(DateTime.UtcNow),
            OpeningFloat = 400m,
            Status = ShiftStatus.Open,
            CreatedAt = DateTime.UtcNow.AddHours(-3),
        };
        db.Shifts.Add(shiftToClose);
        await db.SaveChangesAsync();

        var tenant = new TestTenantContext { TenantId = tenantId };
        var cashierContext = new TestUserContext { UserId = cashier, Role = "Cashier" };
        var closeHandler = new CloseShift_Handler(
            db, tenant, cashierContext, new TestAuditLog(), new DailyReconciliationService(db, tenant));
        await closeHandler.Handle(new CloseShift_Command
        {
            ShiftId = shiftToClose.Id,
            CountedCash = 400m,
        }, CancellationToken.None);

        var shiftOpen = await SeedOpenShift(db, tenantId, cashier, 300m);

        var managerContext = new TestUserContext { UserId = Guid.NewGuid(), Role = "BoutiqueOwner" };
        var listHandler = new ListShifts_Handler(db, tenant, managerContext);

        // Filter by Status = Open
        var openRes = await listHandler.Handle(new ListShifts_Query { Status = ShiftStatus.Open }, CancellationToken.None);
        Assert.True(openRes.IsSuccess);
        Assert.Single(openRes.Data.Items);
        Assert.Equal(shiftOpen.Id, openRes.Data.Items[0].Id);

        // Pagination: Page 1, PageSize 1
        var pagedRes = await listHandler.Handle(new ListShifts_Query { Page = 1, PageSize = 1 }, CancellationToken.None);
        Assert.True(pagedRes.IsSuccess);
        Assert.Single(pagedRes.Data.Items);
        Assert.Equal(2, pagedRes.Data.TotalCount);
        Assert.Equal(1, pagedRes.Data.Page);
        Assert.Equal(1, pagedRes.Data.PageSize);
    }
}
