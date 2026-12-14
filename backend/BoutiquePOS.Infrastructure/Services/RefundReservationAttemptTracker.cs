using BoutiquePOS.Domain.Interfaces;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace BoutiquePOS.Infrastructure.Services;

/// <summary>
/// C4 P0-C correction - see IRefundReservationAttemptTracker for why this exists.
/// Deliberately bypasses the ambient EF Core DbContext/transaction: opens its own
/// physical Npgsql connection per call (same connection string as the main
/// DbContext), runs one UPDATE with no explicit transaction (Npgsql auto-commits
/// a lone statement), and closes it. That write is durable the instant
/// ExecuteNonQueryAsync returns, independent of whatever the caller's own
/// DbContext/transaction does afterward.
/// </summary>
public class RefundReservationAttemptTracker : IRefundReservationAttemptTracker
{
    private readonly string _connectionString;

    public RefundReservationAttemptTracker(IConfiguration configuration)
        : this(configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("DefaultConnection is not configured."))
    {
    }

    /// <summary>Direct construction for callers (tests) that already have a
    /// connection string and have no IConfiguration to build.</summary>
    public RefundReservationAttemptTracker(string connectionString)
    {
        _connectionString = connectionString;
    }

    public async Task<bool> MarkAttemptStartedAsync(
        Guid reservationId, DateTime attemptedAt, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "UPDATE \"RefundReservations\" " +
            "SET \"SettlementAttemptedAt\" = @attemptedAt " +
            "WHERE \"Id\" = @id AND \"State\" = 'Pending' AND \"SettlementAttemptedAt\" IS NULL";
        command.Parameters.AddWithValue("attemptedAt", attemptedAt);
        command.Parameters.AddWithValue("id", reservationId);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task ClearAttemptAsync(
        Guid reservationId, DateTime attemptedAt, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "UPDATE \"RefundReservations\" SET \"SettlementAttemptedAt\" = NULL " +
            "WHERE \"Id\" = @id AND \"SettlementAttemptedAt\" = @attemptedAt";
        command.Parameters.AddWithValue("id", reservationId);
        command.Parameters.AddWithValue("attemptedAt", attemptedAt);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
    public async Task<int> SweepStaleAttemptsAsync(Guid tenantId, TimeSpan staleThreshold, CancellationToken cancellationToken = default)
    {
        var cutoff = DateTime.UtcNow - staleThreshold;
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        // Raw SQL bypasses EF's global per-tenant query filter entirely, so
        // TenantId must be enforced explicitly here - this is NOT optional.
        command.CommandText =
            "UPDATE \"RefundReservations\" SET \"State\" = 'Unknown' " +
            "WHERE \"TenantId\" = @tenantId AND \"State\" = 'Pending' " +
            "AND \"SettlementAttemptedAt\" IS NOT NULL AND \"SettlementAttemptedAt\" < @cutoff";
        command.Parameters.AddWithValue("tenantId", tenantId);
        command.Parameters.AddWithValue("cutoff", cutoff);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
