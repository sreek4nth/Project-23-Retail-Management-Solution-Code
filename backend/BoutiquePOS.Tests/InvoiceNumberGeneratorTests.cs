using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public sealed class PostgreSqlC1FactAttribute : FactAttribute
{
    public PostgreSqlC1FactAttribute()
    {
        var connectionString =
            Environment.GetEnvironmentVariable(
                "ConnectionStrings__DefaultConnection");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Skip = "Set ConnectionStrings__DefaultConnection to the C1 test database to run this integration test.";
            return;
        }

        try
        {
            var connection = new NpgsqlConnectionStringBuilder(connectionString);

            if (!string.Equals(
                    connection.Database,
                    "boutiquepos_c1",
                    StringComparison.OrdinalIgnoreCase))
            {
                Skip = "Safety check: this integration test may only use boutiquepos_c1.";
            }
        }
        catch (ArgumentException)
        {
            Skip = "The C1 test database connection string is invalid.";
        }
    }
}

public class InvoiceNumberGeneratorTests
{
    [PostgreSqlC1Fact]
    public async Task SequenceAllocation_RollsBackWithCallerTransaction()
    {
        var connectionString =
            Environment.GetEnvironmentVariable(
                "ConnectionStrings__DefaultConnection");

        Assert.False(string.IsNullOrWhiteSpace(connectionString));

        var connection = new NpgsqlConnectionStringBuilder(connectionString);

        Assert.True(
            string.Equals(
                "boutiquepos_c1",
                connection.Database,
                StringComparison.OrdinalIgnoreCase),
            "Integration tests must use the boutiquepos_c1 database.");

        var tenantId = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tenantId, "c1-rollback-test");

        var options = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        string generatedNumber;

        await using (var db = new BoutiqueDbContext(options, tenant))
        {
            await using var transaction =
                await db.Database.BeginTransactionAsync();

            var generator = new InvoiceNumberGenerator(db, tenant);

            generatedNumber = await generator.GenerateNextInvoiceNumberAsync();

            // The format should be INV/YY-YY/0001 (or whatever the current FY is)
            Assert.StartsWith("INV/", generatedNumber);
            Assert.EndsWith("/0001", generatedNumber);

            // Intentionally do not commit.
            // Disposing the transaction should roll back sequence allocation.
        }

        await using var verificationDb =
            new BoutiqueDbContext(options, tenant);

        var sequenceExists = await verificationDb.InvoiceSeries
            .IgnoreQueryFilters()
            .AnyAsync(sequence => sequence.TenantId == tenantId);

        Assert.False(
            sequenceExists,
            "The invoice series should not exist after transaction rollback.");
    }
}