using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;

namespace BoutiquePOS.Infrastructure.Integrations;

// Phase 10 scope is "connector foundation" only (Phase Document 10.5) — this class
// satisfies IEcommerceConnector so the provider can be registered, selected in the UI,
// and configured end-to-end, but sync operations intentionally throw NotSupportedException
// rather than a half-built parallel implementation of Shopify's logic. Real WooCommerce
// REST API calls are explicitly future-phase scope (Rule 12 — no overbuilding).
public class WooCommerceConnector : IEcommerceConnector
{
    public IntegrationProviderType ProviderType => IntegrationProviderType.WooCommerce;

    public Task<ConnectorTestResult> TestConnectionAsync(
        IReadOnlyDictionary<string, string> credentials, CancellationToken cancellationToken = default)
    {
        var hasUrl = credentials.ContainsKey("StoreUrl");
        var hasKeys = credentials.ContainsKey("ConsumerKey") && credentials.ContainsKey("ConsumerSecret");

        if (!hasUrl || !hasKeys)
        {
            return Task.FromResult(new ConnectorTestResult(
                false, "WooCommerce requires 'StoreUrl', 'ConsumerKey', and 'ConsumerSecret' credentials."));
        }

        // Foundation only: credentials are structurally validated and stored, but no live
        // call is made to the WooCommerce REST API in Phase 10.
        return Task.FromResult(new ConnectorTestResult(
            true, "WooCommerce credentials captured. Live connectivity check is not yet implemented (foundation phase)."));
    }

    public Task<IReadOnlyList<ExternalProductDto>> FetchProductsAsync(
        IReadOnlyDictionary<string, string> credentials, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException(
            "WooCommerce product sync is not implemented in this phase. Only connector configuration (10.5) is in scope.");

    public Task<ConnectorPushResult> PushInventoryAsync(
        IReadOnlyDictionary<string, string> credentials,
        IEnumerable<InventoryUpdateDto> updates,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException(
            "WooCommerce inventory sync is not implemented in this phase. Only connector configuration (10.5) is in scope.");

    public Task<IReadOnlyList<ExternalOrderDto>> FetchOrdersAsync(
        IReadOnlyDictionary<string, string> credentials, DateTime since, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException(
            "WooCommerce order import is not implemented in this phase. Only connector configuration (10.5) is in scope.");
}
