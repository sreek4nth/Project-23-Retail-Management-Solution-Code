using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.API.Health;

/// <summary>W1 A2: readiness dependency check, injectable so failure handling can be tested.</summary>
public interface IReadinessProbe
{
    Task CheckAsync(CancellationToken cancellationToken);
}

public sealed class DatabaseReadinessProbe : IReadinessProbe
{
    private readonly BoutiqueDbContext _db;

    public DatabaseReadinessProbe(BoutiqueDbContext db) => _db = db;

    public async Task CheckAsync(CancellationToken cancellationToken) =>
        await _db.Database.ExecuteSqlRawAsync("SELECT 1", cancellationToken);
}