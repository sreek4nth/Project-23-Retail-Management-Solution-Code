using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Integrations;

// Key/value credential store per provider (e.g. "ShopDomain", "AdminApiAccessToken",
// "WebhookSecret", "RazorpayKeyId"). Deliberately generic instead of provider-specific
// columns so new providers/fields never require a schema change.
public class IntegrationCredential : TenantAwareEntity
{
    public Guid IntegrationProviderId { get; set; }
    public IntegrationProvider? IntegrationProvider { get; set; }

    public string CredentialKey { get; set; } = string.Empty;

    // Encrypted at rest via ICredentialEncryptionService (ASP.NET Data Protection).
    // Never returned in plaintext by any API response.
    public string EncryptedValue { get; set; } = string.Empty;
}
