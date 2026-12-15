using Microsoft.EntityFrameworkCore;
using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure;
using BoutiquePOS.Infrastructure.Integrations;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.API.Health;
using BoutiquePOS.API.Middleware;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.FileProviders;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters
            .Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
    });
builder.Services.AddEndpointsApiExplorer();

builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter 'Bearer' followed by a space and your JWT token."
    });

    options.AddSecurityDefinition("TenantSlug", new OpenApiSecurityScheme
    {
        Name = "X-Tenant-Slug",
        Type = SecuritySchemeType.ApiKey,
        In = ParameterLocation.Header,
        Description = "Enter your tenant's slug (e.g. \"abc-boutique\")."
    });

    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = new List<string>(),
        [new OpenApiSecuritySchemeReference("TenantSlug", document)] = new List<string>()
    });
});

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddHttpClient<ShopifyApiClient>();
builder.Services.AddScoped<ICredentialEncryptionService, CredentialEncryptionService>();
builder.Services.AddScoped<IEcommerceConnector, ShopifyConnector>();
builder.Services.AddScoped<IEcommerceConnector, WooCommerceConnector>();
builder.Services.AddScoped<INotificationSender, WhatsAppNotificationSender>();

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(PolicyNames.RequireSuperAdmin, policy => policy.RequireRole("SuperAdmin"));
    options.AddPolicy(PolicyNames.RequireOwner, policy => policy.RequireRole("BoutiqueOwner", "SuperAdmin"));
    options.AddPolicy(PolicyNames.RequireManager, policy => policy.RequireRole("StoreManager", "BoutiqueOwner", "SuperAdmin"));
    options.AddPolicy(PolicyNames.RequireCashier, policy => policy.RequireRole("Cashier", "StoreManager", "BoutiqueOwner", "SuperAdmin"));
    options.AddPolicy(PolicyNames.OwnerOrManager, policy => policy.RequireRole("BoutiqueOwner", "StoreManager", "SuperAdmin"));
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
    {
        policy.WithOrigins(
                builder.Configuration["AllowedOrigins"] ?? "http://localhost:5173",
                "http://localhost:5210")
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

// W1 A2: injectable readiness dependency check.
builder.Services.AddScoped<IReadinessProbe, DatabaseReadinessProbe>();

// W1 A4: honour X-Forwarded-For / X-Forwarded-Proto only from explicitly trusted proxies
// (configuration ForwardedHeaders:KnownProxies, comma-separated IP addresses). Off when empty.
var trustedProxies = new List<System.Net.IPAddress>();
foreach (var entry in (builder.Configuration["ForwardedHeaders:KnownProxies"] ?? string.Empty)
             .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
{
    if (!System.Net.IPAddress.TryParse(entry, out var proxyAddress))
        throw new InvalidOperationException("ForwardedHeaders:KnownProxies contains an entry that is not an IP address.");
    trustedProxies.Add(proxyAddress);
}
if (trustedProxies.Count > 0)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;
        options.KnownProxies.Clear();
        foreach (var proxyAddress in trustedProxies)
            options.KnownProxies.Add(proxyAddress);
    });
}

var app = builder.Build();

if (trustedProxies.Count > 0)
{
    app.UseForwardedHeaders();
}

// W1 A3: correlation ID on every request, response and log scope (before the exception handler).
app.UseMiddleware<CorrelationIdMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var feature = context.Features.Get<IExceptionHandlerFeature>();
        var exception = feature?.Error;

        if (exception is not null && exception.GetType().Name == "ValidationException")
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            context.Response.ContentType = "application/json";

            var errorsProperty = exception.GetType().GetProperty("Errors");
            var errorsValue = errorsProperty?.GetValue(exception);

            await context.Response.WriteAsJsonAsync(new
            {
                error = "One or more validation failures occurred.",
                errors = errorsValue,
            });
            return;
        }

        if (exception is not null && exception.GetType().Name == "NotFoundException")
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.ContentType = "application/json";

            var messageProperty = exception.GetType().GetProperty("Message");
            var messageValue = messageProperty?.GetValue(exception) as string ?? "The requested resource was not found.";

            await context.Response.WriteAsJsonAsync(new { error = messageValue });
            return;
        }

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new
        {
            error = "An unexpected error occurred. Please try again or contact support.",
        });
    });
});

// C2: Serve the production frontend from the built dist/ folder.
var distPath = Path.GetFullPath(Path.Combine(
    builder.Environment.ContentRootPath, "..", "..",
    "frontend", "boutiquepos-web", "dist"));

if (Directory.Exists(distPath))
{
    var fileProvider = new PhysicalFileProvider(distPath);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = fileProvider });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = fileProvider });
}

app.UseCors("AllowFrontend");

app.UseAuthentication();
app.UseMiddleware<TenantResolverMiddleware>();
app.UseAuthorization();

app.MapGet("/health/live", () => Results.Ok(new
{
    status = "alive",
    service = "BoutiquePOS API",
    version = "Phase 10",
    time = DateTime.UtcNow,
}));

// W1 A2: the readiness response never contains exception details; they go to the server log only.
app.MapGet("/health/ready", async (IReadinessProbe probe, ILoggerFactory loggerFactory, CancellationToken cancellationToken) =>
{
    try
    {
        await probe.CheckAsync(cancellationToken);
        return Results.Ok(new
        {
            status = "ready",
            service = "BoutiquePOS API",
            database = "connected",
            time = DateTime.UtcNow
        });
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        loggerFactory.CreateLogger("Health.Readiness").LogWarning(ex, "Readiness check failed.");
        return Results.Json(new
        {
            status = "degraded",
            service = "BoutiquePOS API",
            database = "disconnected",
            time = DateTime.UtcNow
        }, statusCode: 503);
    }
});

app.MapControllers();

// C2: SPA fallback for React router (e.g. /login, /dashboard) ? must be after MapControllers
if (Directory.Exists(distPath))
{
    app.MapFallbackToFile("index.html", new StaticFileOptions { FileProvider = new PhysicalFileProvider(distPath) });
}

app.Run();

// C4 VAL-SEC-01/02: lets the test project host the real API in-process
// (WebApplicationFactory<Program>). No runtime effect.
public partial class Program { }
