using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Billing.NextInvoiceNumber;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// ENH-16 / REQ-08: the counter shows the number the next saved bill would get.
// The peek is read only: it reserves nothing and writes nothing, so the GST invoice series keeps no gaps.
public class ENH16_NextInvoiceNumber_Tests
{
    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    private static TenantContext NewTenant()
    {
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "enh16-" + tid.ToString("N")[..8]);
        return tenant;
    }

    [PostgreSqlC1Fact]
    public async Task First_bill_of_the_year_is_0001_and_the_peek_writes_nothing()
    {
        var options = Options();
        var tenant = NewTenant();
        await using var db = new BoutiqueDbContext(options, tenant);

        var r = await new GetNextInvoiceNumber_Handler(db, tenant).Handle(new GetNextInvoiceNumber_Query(), default);
        var again = await new GetNextInvoiceNumber_Handler(db, tenant).Handle(new GetNextInvoiceNumber_Query(), default);

        Assert.True(r.IsSuccess);
        Assert.StartsWith("INV/", r.Data!.NextInvoiceNumber);
        Assert.EndsWith("/0001", r.Data.NextInvoiceNumber);
        Assert.True(r.Data.IsExpected);
        Assert.Equal(r.Data.NextInvoiceNumber, again.Data!.NextInvoiceNumber);          // asking twice reserves nothing
        Assert.False(await db.InvoiceSeries.IgnoreQueryFilters().AnyAsync(s => s.TenantId == tenant.TenantId));
    }

    [PostgreSqlC1Fact]
    public async Task Peek_matches_the_number_the_next_save_gets()
    {
        var options = Options();
        var tenant = NewTenant();

        string expected;
        await using (var db = new BoutiqueDbContext(options, tenant))
        {
            // One bill already saved in this tenant's series.
            await using var tx = await db.Database.BeginTransactionAsync();
            var first = await new InvoiceNumberGenerator(db, tenant).GenerateNextInvoiceNumberAsync();
            await tx.CommitAsync();
            Assert.EndsWith("/0001", first);

            expected = (await new GetNextInvoiceNumber_Handler(db, tenant).Handle(new GetNextInvoiceNumber_Query(), default)).Data!.NextInvoiceNumber;
            Assert.EndsWith("/0002", expected);
        }

        await using (var db = new BoutiqueDbContext(options, tenant))
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var second = await new InvoiceNumberGenerator(db, tenant).GenerateNextInvoiceNumberAsync();
            await tx.CommitAsync();
            Assert.Equal(expected, second);   // the number shown as "next" is the one the save gave
        }
    }
}
