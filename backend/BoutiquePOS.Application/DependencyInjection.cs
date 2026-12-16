using BoutiquePOS.Application.Common.Behaviours;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace BoutiquePOS.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddMediatR(cfg =>
            cfg.RegisterServicesFromAssembly(typeof(DependencyInjection).Assembly));

        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);

        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehaviour<,>));
        services.AddScoped<BoutiquePOS.Application.Common.Billing.IInvoiceNumberGenerator,
                            BoutiquePOS.Application.Common.Billing.InvoiceNumberGenerator>();

        services.AddScoped<BoutiquePOS.Application.Features.Reconciliation.Daily.IDailyReconciliationService,
                            BoutiquePOS.Application.Features.Reconciliation.Daily.DailyReconciliationService>();
                                    // W1 NR-02: per-request shop scope resolved from active grants.
        services.AddScoped<BoutiquePOS.Application.Features.Organization.IShopScopeService,
                            BoutiquePOS.Application.Features.Organization.ShopScopeService>();
                                    // W1 NR-22: supported settings (platform defaults, types, allowed levels).
        services.AddSingleton<BoutiquePOS.Application.Features.Settings.ISettingRegistry>(
            BoutiquePOS.Application.Features.Settings.SettingRegistry.Default);

        return services;
    }
}