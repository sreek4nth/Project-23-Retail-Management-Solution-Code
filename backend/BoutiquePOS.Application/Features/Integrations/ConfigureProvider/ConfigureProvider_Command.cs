using BoutiquePOS.Domain.Enums;
using MediatR;

namespace BoutiquePOS.Application.Features.Integrations.ConfigureProvider;

// Upserts a provider + its credentials for the current tenant. If a provider of this
// type already exists for the tenant, it is updated in place (one provider row per
// tenant per type — see IntegrationProviderConfiguration's unique index).
public record ConfigureProvider_Command(
    IntegrationProviderType ProviderType,
    string DisplayName,
    bool IsEnabled,
    Dictionary<string, string> Credentials
) : IRequest<ConfigureProvider_Response>;
