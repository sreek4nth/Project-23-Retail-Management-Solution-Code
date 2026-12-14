using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Infrastructure.Services;

/// <summary>
/// C4 Phase D - implementation of IStoreCreditService. Acquires StoreCreditAccount
/// FOR UPDATE, writes StoreCreditLedger row, updates CurrentBalance. All in the
/// caller's transaction (does not call SaveChanges - caller does).
/// See C4 ADR 004 D5, D6.
/// </summary>
public class StoreCreditService : IStoreCreditService
{
    private readonly IAppDbContext _db;

    public StoreCreditService(IAppDbContext db)
    {
        _db = db;
    }

    public async Task IssueAsync(
        Guid tenantId, Guid customerId, decimal amount,
        string referenceType, Guid? referenceId, Guid userId,
        CancellationToken cancellationToken = default)
    {
        if (amount <= 0m)
            throw new InvalidOperationException("Issue amount must be positive.");

        var account = await GetOrCreateAccountForUpdateAsync(tenantId, customerId, cancellationToken);

        account.CurrentBalance += amount;
        account.RowVersion += 1;
        account.UpdatedAt = DateTime.UtcNow;

        _db.StoreCreditLedgers.Add(new StoreCreditLedger
        {
            TenantId = tenantId,
            CustomerId = customerId,
            AmountDelta = +amount,
            BalanceAfter = account.CurrentBalance,
            ReferenceType = referenceType,
            ReferenceId = referenceId,
            PostedAt = DateTime.UtcNow,
            CreatedByUserId = userId,
            CreatedAt = DateTime.UtcNow,
        });
    }

    public async Task RedeemAsync(
        Guid tenantId, Guid customerId, decimal amount,
        string referenceType, Guid? referenceId, Guid userId,
        CancellationToken cancellationToken = default)
    {
        if (amount <= 0m)
            throw new InvalidOperationException("Redeem amount must be positive.");

        var account = await GetOrCreateAccountForUpdateAsync(tenantId, customerId, cancellationToken);

        if (account.CurrentBalance < amount)
            throw new InvalidOperationException(
                $"Insufficient store credit. Available {account.CurrentBalance:F2}, requested {amount:F2}.");

        account.CurrentBalance -= amount;
        account.RowVersion += 1;
        account.UpdatedAt = DateTime.UtcNow;

        _db.StoreCreditLedgers.Add(new StoreCreditLedger
        {
            TenantId = tenantId,
            CustomerId = customerId,
            AmountDelta = -amount,
            BalanceAfter = account.CurrentBalance,
            ReferenceType = referenceType,
            ReferenceId = referenceId,
            PostedAt = DateTime.UtcNow,
            CreatedByUserId = userId,
            CreatedAt = DateTime.UtcNow,
        });
    }

    public async Task<decimal> GetBalanceAsync(
        Guid tenantId, Guid customerId,
        CancellationToken cancellationToken = default)
    {
        return await _db.StoreCreditLedgers
            .Where(l => l.TenantId == tenantId && l.CustomerId == customerId)
            .SumAsync(l => (decimal?)l.AmountDelta, cancellationToken) ?? 0m;
    }

    private async Task<StoreCreditAccount> GetOrCreateAccountForUpdateAsync(
        Guid tenantId, Guid customerId, CancellationToken cancellationToken)
    {
        var existing = await _db.StoreCreditAccounts
            .FromSqlRaw(
                "SELECT * FROM store_credit_accounts WHERE \"TenantId\" = {0} AND \"CustomerId\" = {1} FOR UPDATE",
                tenantId, customerId)
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(cancellationToken);

        if (existing is not null)
            return existing;

        var created = new StoreCreditAccount
        {
            TenantId = tenantId,
            CustomerId = customerId,
            CurrentBalance = 0m,
            RowVersion = 0,
            CreatedAt = DateTime.UtcNow,
        };
        _db.StoreCreditAccounts.Add(created);
        return created;
    }
}