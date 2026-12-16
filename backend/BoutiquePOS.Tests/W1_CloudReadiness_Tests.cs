using System.Net;
using BoutiquePOS.API.Health;
using BoutiquePOS.API.Middleware;
using BoutiquePOS.Infrastructure;
using BoutiquePOS.Infrastructure.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BoutiquePOS.Tests;

// W1 slice 1 (cloud readiness A1–A3). No database required: these run in every environment.

public class W1_JwtSecretPolicy_Tests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Missing_secret_is_rejected(string? secret)
    {
        Assert.NotNull(JwtSecretPolicy.GetProblem(secret));
    }

    [Theory]
    [InlineData("SET_VIA_USER_SECRETS_OR_ENV")]
    [InlineData("set_via_user_secrets_or_env")]
    [InlineData("  CHANGE_THIS_TO_A_SECURE_32_CHAR_KEY  ")]
    public void Known_placeholders_are_rejected_regardless_of_case_or_padding(string secret)
    {
        Assert.NotNull(JwtSecretPolicy.GetProblem(secret));
    }

    [Fact]
    public void Secret_shorter_than_32_bytes_is_rejected()
    {
        Assert.NotNull(JwtSecretPolicy.GetProblem(new string('k', 31)));
    }

    [Fact]
    public void Secret_of_32_bytes_or_more_is_accepted()
    {
        Assert.Null(JwtSecretPolicy.GetProblem(new string('k', 32)));
        Assert.Null(JwtSecretPolicy.GetProblem(SecurityApiFactory.TestJwtSecret));
    }

    [Fact]
    public void Rejection_message_never_contains_the_configured_value()
    {
        const string shortSecret = "my-short-but-private-value";
        var ex = Assert.Throws<InvalidOperationException>(() => JwtSecretPolicy.EnsureValid(shortSecret));
        Assert.DoesNotContain(shortSecret, ex.Message);
    }

    [Fact]
    public void AddInfrastructure_refuses_a_placeholder_secret()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=unused;Username=unused;Password=unused",
                ["Jwt:Secret"] = "SET_VIA_USER_SECRETS_OR_ENV",
                ["Jwt:Issuer"] = "BoutiquePOS",
            })
            .Build();

        var ex = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddInfrastructure(configuration));
        Assert.Contains("placeholder", ex.Message);
    }
}

public class W1_CorrelationId_Tests
{
    [Fact]
    public void Missing_header_gets_a_new_identifier()
    {
        var id = CorrelationIdMiddleware.Resolve(null);
        Assert.Matches("^[0-9a-f]{32}$", id);
    }

    [Theory]
    [InlineData("abc-123")]
    [InlineData("req_2026.12.15")]
    public void Safe_incoming_identifier_is_reused(string incoming)
    {
        Assert.Equal(incoming, CorrelationIdMiddleware.Resolve(incoming));
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("line\r\nbreak")]
    [InlineData("<script>")]
    public void Unsafe_incoming_identifier_is_replaced(string incoming)
    {
        var id = CorrelationIdMiddleware.Resolve(incoming);
        Assert.NotEqual(incoming, id);
        Assert.Matches("^[0-9a-f]{32}$", id);
    }

    [Fact]
    public void Overlong_incoming_identifier_is_replaced()
    {
        var incoming = new string('a', 65);
        Assert.NotEqual(incoming, CorrelationIdMiddleware.Resolve(incoming));
    }

    [Fact]
    public async Task Middleware_sets_trace_identifier_and_calls_next()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[CorrelationIdMiddleware.HeaderName] = "client-supplied-1";
        var nextCalled = false;
        var middleware = new CorrelationIdMiddleware(_ => { nextCalled = true; return Task.CompletedTask; },
            NullLogger<CorrelationIdMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        Assert.True(nextCalled);
        Assert.Equal("client-supplied-1", context.TraceIdentifier);
    }
}

/// <summary>Hosts the real API pipeline with a replaceable readiness probe. No database needed.</summary>
public sealed class CloudReadinessApiFactory : WebApplicationFactory<Program>
{
    public const string ProbeFailureDetail = "Host=db-internal-7;Password=do-not-leak";

    public CloudReadinessApiFactory()
    {
        // Same values as SecurityApiFactory, so parallel test classes never disagree.
        Environment.SetEnvironmentVariable("Jwt__Secret", SecurityApiFactory.TestJwtSecret);
        Environment.SetEnvironmentVariable("Jwt__Issuer", "BoutiquePOS");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureTestServices(services =>
            services.AddScoped<IReadinessProbe>(_ => new FailingProbe()));
    }

    private sealed class FailingProbe : IReadinessProbe
    {
        public Task CheckAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException(ProbeFailureDetail);
    }
}

public class W1_HealthAndCorrelation_Http_Tests : IClassFixture<CloudReadinessApiFactory>
{
    private readonly CloudReadinessApiFactory _factory;

    public W1_HealthAndCorrelation_Http_Tests(CloudReadinessApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Readiness_failure_returns_503_without_exception_details()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/health/ready");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("disconnected", body);
        Assert.DoesNotContain("db-internal-7", body);
        Assert.DoesNotContain("do-not-leak", body);
        Assert.DoesNotContain("InvalidOperationException", body);
    }

    [Fact]
    public async Task Supplied_correlation_id_is_echoed_on_the_response()
    {
        var client = _factory.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Add(CorrelationIdMiddleware.HeaderName, "smoke-check-42");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("smoke-check-42", response.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single());
    }

    [Fact]
    public async Task Correlation_id_is_issued_even_on_error_responses()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        Assert.Matches("^[0-9a-f]{32}$", response.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single());
    }
}