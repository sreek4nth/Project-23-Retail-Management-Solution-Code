using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Application.Features.Integrations.ConfigureProvider;

public record ConfigureProvider_Response(
    Guid IntegrationProviderId,
    IntegrationProviderType ProviderType,
    string DisplayName,
    bool IsEnabled
);
