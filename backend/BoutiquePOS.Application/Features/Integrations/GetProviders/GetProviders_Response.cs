using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Application.Features.Integrations.GetProviders;

public record GetProviders_Response(
    Guid IntegrationProviderId,
    IntegrationProviderType ProviderType,
    string DisplayName,
    bool IsEnabled,
    DateTime? LastTestedAt,
    bool? LastTestSucceeded,
    // Credential keys only — values are never returned by any endpoint.
    List<string> ConfiguredCredentialKeys
);
