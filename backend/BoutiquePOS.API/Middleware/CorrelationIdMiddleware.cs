using System.Text.RegularExpressions;

namespace BoutiquePOS.API.Middleware;

/// <summary>
/// W1 A3: every request carries a correlation ID. A safe incoming X-Correlation-ID is reused;
/// otherwise a new one is issued. The ID is the request's TraceIdentifier, is added to the
/// logging scope and is returned on every response (including error responses).
/// </summary>
public sealed partial class CorrelationIdMiddleware
{
    public const string HeaderName = "X-Correlation-ID";

    private readonly RequestDelegate _next;
    private readonly ILogger<CorrelationIdMiddleware> _logger;

    public CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    [GeneratedRegex("^[A-Za-z0-9._-]{1,64}$")]
    private static partial Regex SafeId();

    /// <summary>Reuses a safe incoming ID (1–64 of A–Z, a–z, 0–9, '.', '_', '-'); otherwise issues a new one.</summary>
    public static string Resolve(string? incoming) =>
        !string.IsNullOrEmpty(incoming) && SafeId().IsMatch(incoming)
            ? incoming
            : Guid.NewGuid().ToString("N");

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = Resolve(context.Request.Headers[HeaderName].FirstOrDefault());
        context.TraceIdentifier = correlationId;

        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        using (_logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
        {
            await _next(context);
        }
    }
}