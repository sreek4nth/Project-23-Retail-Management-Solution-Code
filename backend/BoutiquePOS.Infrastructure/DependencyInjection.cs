using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Identity;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using BoutiquePOS.Infrastructure.Services;
namespace BoutiquePOS.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<BoutiqueDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("DefaultConnection")));

        services.AddScoped<IAppDbContext>(sp =>
            sp.GetRequiredService<BoutiqueDbContext>());

        // Multi-tenancy
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp =>
            sp.GetRequiredService<TenantContext>());

        // Identity
        services.AddScoped<IJwtService, JwtService>();
        services.AddScoped<IPasswordHasher, PasswordHasher>();

        // Current user
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUserContext, CurrentUserContext>();
        // W3 slice 6: local PDF text reading (no external service).
        services.AddSingleton<BoutiquePOS.Application.Common.Documents.IPdfTextReader, BoutiquePOS.Infrastructure.Documents.PdfPigTextReader>();
        // W3 slice 7: OCR with the Tesseract program, run as a separate process (no external service).
        services.AddSingleton<BoutiquePOS.Application.Common.Documents.IOcrEngine, BoutiquePOS.Infrastructure.Documents.TesseractOcrEngine>();
        // W3 slice 9: optional outside reading provider boundary. NO adapter (IExtractionProvider) is
        // registered in this build, so no outside or paid call is possible; the allow list is empty by default.
        services.AddSingleton<BoutiquePOS.Application.Common.Documents.ICredentialResolver, BoutiquePOS.Infrastructure.Documents.EnvironmentCredentialResolver>();
        services.AddSingleton<BoutiquePOS.Application.Common.Documents.IProviderAllowList, BoutiquePOS.Infrastructure.Documents.ConfigurationProviderAllowList>();

        // Phase 7 ? Audit logging
services.AddScoped<IAuditLogService, AuditLogService>();

        // C4 Phase D - store credit
        services.AddScoped<IStoreCreditService, StoreCreditService>();

        // C4 P0-C correction - independent-connection attempt tracker
        services.AddScoped<IRefundReservationAttemptTracker, RefundReservationAttemptTracker>();

        // JWT Authentication
        // W1 A1 / ENG-08: reject missing, placeholder or short secrets in every environment.
        var jwtSecret = BoutiquePOS.Infrastructure.Security.JwtSecretPolicy.EnsureValid(configuration["Jwt:Secret"]);

        services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        })
        .AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(
                    Encoding.UTF8.GetBytes(jwtSecret)),
                ValidateIssuer = true,
                ValidIssuer = configuration["Jwt:Issuer"],
                ValidateAudience = false,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero
            };
        });

        return services;
    }
}