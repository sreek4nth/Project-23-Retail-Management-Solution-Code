using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Integrations;

// One row per tenant per external provider (Shopify, WooCommerce, Razorpay, WhatsApp).
// Holds only non-secret configuration; secrets live in IntegrationCredential.
public class IntegrationProvider : TenantAwareEntity
{
    public IntegrationProviderType ProviderType { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }
    public DateTime? LastTestedAt { get; set; }
    public bool? LastTestSucceeded { get; set; }

    public ICollection<IntegrationCredential> Credentials { get; set; } = new List<IntegrationCredential>();
    public ICollection<IntegrationMapping> Mappings { get; set; } = new List<IntegrationMapping>();
}
