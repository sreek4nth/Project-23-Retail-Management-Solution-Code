using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Tests;

/// <summary>
/// C4 P0-6 test support: cash postings now require the acting user's open shift.
/// EnsureOpenAsync gives a test user an open shift (creating the users row first
/// when the test used a bare Guid, since shifts has FKs to users). Idempotent:
/// returns the user's existing open shift when there is one.
/// </summary>
public static class TestShifts
{
    public static async Task<Guid> EnsureOpenAsync(
        BoutiqueDbContext db, Guid tenantId, Guid userId, decimal openingFloat = 0m)
    {
        var existing = await db.Shifts.IgnoreQueryFilters()
            .Where(s => s.TenantId == tenantId && s.CashierUserId == userId && s.Status == ShiftStatus.Open)
            .Select(s => (Guid?)s.Id)
            .FirstOrDefaultAsync();
        if (existing.HasValue) return existing.Value;

        var userExists = await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Id == userId);
        if (!userExists)
        {
            db.Users.Add(new User
            {
                Id           = userId,
                TenantId     = tenantId,
                Email        = $"shift-user-{userId:N}@example.com",
                PasswordHash = "x",
                FullName     = "Shift Test User",
                Role         = UserRole.Cashier,
                IsActive     = true,
                CreatedAt    = DateTime.UtcNow,
            });
        }

        var shift = new Shift
        {
            TenantId       = tenantId,
            StoreId        = tenantId,
            CashierUserId  = userId,
            OpenedByUserId = userId,
            OpenedAt       = DateTime.UtcNow,
            BusinessDate   = DateOnly.FromDateTime(DateTime.UtcNow),
            OpeningFloat   = openingFloat,
            Status         = ShiftStatus.Open,
            CreatedAt      = DateTime.UtcNow,
        };
        db.Shifts.Add(shift);
        await db.SaveChangesAsync();
        return shift.Id;
    }
}
