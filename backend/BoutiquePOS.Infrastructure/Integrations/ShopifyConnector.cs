using System.Text.Json;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;

namespace BoutiquePOS.Infrastructure.Integrations;

// Real implementation of IEcommerceConnector for Shopify.
// Credentials dictionary keys expected: "ShopDomain", "AdminApiAccessToken",
// and for inventory sync, "LocationId" (Shopify location id to push stock against).
public class ShopifyConnector : IEcommerceConnector
{
    private readonly ShopifyApiClient _client;

    public ShopifyConnector(ShopifyApiClient client)
    {
        _client = client;
    }

    public IntegrationProviderType ProviderType => IntegrationProviderType.Shopify;

    public async Task<ConnectorTestResult> TestConnectionAsync(
        IReadOnlyDictionary<string, string> credentials, CancellationToken cancellationToken = default)
    {
        var (shopDomain, accessToken) = ExtractCoreCredentials(credentials);
        var (success, shopName, error) = await _client.GetShopInfoAsync(shopDomain, accessToken, cancellationToken);

        return success
            ? new ConnectorTestResult(true, $"Connected to Shopify store '{shopName}'.")
            : new ConnectorTestResult(false, error ?? "Unable to connect to Shopify.");
    }

    public async Task<IReadOnlyList<ExternalProductDto>> FetchProductsAsync(
        IReadOnlyDictionary<string, string> credentials, CancellationToken cancellationToken = default)
    {
        var (shopDomain, accessToken) = ExtractCoreCredentials(credentials);
        var results = new List<ExternalProductDto>();

        var json = await _client.GetProductsPageAsync(shopDomain, accessToken, 100, null, cancellationToken);
        using var doc = JsonDocument.Parse(json);

        if (!doc.RootElement.TryGetProperty("products", out var products)) return results;

        foreach (var product in products.EnumerateArray())
        {
            var productId = product.GetProperty("id").GetRawText();
            var title = product.GetProperty("title").GetString() ?? string.Empty;

            if (!product.TryGetProperty("variants", out var variants)) continue;

            foreach (var variant in variants.EnumerateArray())
            {
                results.Add(new ExternalProductDto(
                    ExternalProductId: productId,
                    ExternalVariantId: variant.GetProperty("id").GetRawText(),
                    Sku: variant.TryGetProperty("sku", out var sku) ? sku.GetString() ?? string.Empty : string.Empty,
                    Title: title,
                    Price: variant.TryGetProperty("price", out var price) && decimal.TryParse(price.GetString(), out var p) ? p : 0m));
            }
        }

        return results;
    }

    public async Task<ConnectorPushResult> PushInventoryAsync(
        IReadOnlyDictionary<string, string> credentials,
        IEnumerable<InventoryUpdateDto> updates,
        CancellationToken cancellationToken = default)
    {
        var (shopDomain, accessToken) = ExtractCoreCredentials(credentials);

        if (!credentials.TryGetValue("LocationId", out var locationIdStr) ||
            !long.TryParse(locationIdStr, out var locationId))
        {
            return new ConnectorPushResult(0, 0, new[] { "Missing or invalid 'LocationId' credential for this provider." });
        }

        var errors = new List<string>();
        int successCount = 0, failureCount = 0;

        foreach (var update in updates)
        {
            if (!long.TryParse(update.ExternalVariantId, out var inventoryItemId))
            {
                failureCount++;
                errors.Add($"Invalid external variant id: {update.ExternalVariantId}");
                continue;
            }

            var ok = await _client.SetInventoryLevelAsync(
                shopDomain, accessToken, inventoryItemId, locationId, (int)update.AvailableQuantity, cancellationToken);

            if (ok) successCount++;
            else
            {
                failureCount++;
                errors.Add($"Failed to push inventory for variant {update.ExternalVariantId}");
            }
        }

        return new ConnectorPushResult(successCount, failureCount, errors);
    }

    public async Task<IReadOnlyList<ExternalOrderDto>> FetchOrdersAsync(
        IReadOnlyDictionary<string, string> credentials, DateTime since, CancellationToken cancellationToken = default)
    {
        var (shopDomain, accessToken) = ExtractCoreCredentials(credentials);
        var json = await _client.GetOrdersAsync(shopDomain, accessToken, since, cancellationToken);

        using var doc = JsonDocument.Parse(json);
        var results = new List<ExternalOrderDto>();

        if (!doc.RootElement.TryGetProperty("orders", out var orders)) return results;

        foreach (var order in orders.EnumerateArray())
        {
            var lines = new List<ExternalOrderLineDto>();
            if (order.TryGetProperty("line_items", out var lineItems))
            {
                foreach (var line in lineItems.EnumerateArray())
                {
                    lines.Add(new ExternalOrderLineDto(
                        ExternalProductId: line.TryGetProperty("product_id", out var pid) ? pid.GetRawText() : string.Empty,
                        ExternalVariantId: line.TryGetProperty("variant_id", out var vid) ? vid.GetRawText() : string.Empty,
                        Quantity: line.TryGetProperty("quantity", out var qty) ? qty.GetInt32() : 0,
                        UnitPrice: line.TryGetProperty("price", out var price) && decimal.TryParse(price.GetString(), out var p) ? p : 0m));
                }
            }

            results.Add(new ExternalOrderDto(
                ExternalOrderId: order.GetProperty("id").GetRawText(),
                ExternalOrderNumber: order.TryGetProperty("name", out var name) ? name.GetString() ?? string.Empty : string.Empty,
                OrderedAt: order.TryGetProperty("created_at", out var createdAt) && DateTime.TryParse(createdAt.GetString(), out var dt) ? dt : DateTime.UtcNow,
                CustomerName: order.TryGetProperty("customer", out var customer) && customer.TryGetProperty("first_name", out var fn) ? fn.GetString() : null,
                CustomerPhone: order.TryGetProperty("phone", out var phone) ? phone.GetString() : null,
                TotalAmount: order.TryGetProperty("total_price", out var total) && decimal.TryParse(total.GetString(), out var t) ? t : 0m,
                Currency: order.TryGetProperty("currency", out var currency) ? currency.GetString() ?? "INR" : "INR",
                PaymentReference: order.TryGetProperty("payment_gateway_names", out var pg) && pg.GetArrayLength() > 0 ? pg[0].GetString() : null,
                RawPayloadJson: order.GetRawText(),
                Lines: lines));
        }

        return results;
    }

    private static (string ShopDomain, string AccessToken) ExtractCoreCredentials(
        IReadOnlyDictionary<string, string> credentials)
    {
        if (!credentials.TryGetValue("ShopDomain", out var shopDomain) || string.IsNullOrWhiteSpace(shopDomain))
            throw new InvalidOperationException("Missing 'ShopDomain' credential for Shopify provider.");

        if (!credentials.TryGetValue("AdminApiAccessToken", out var accessToken) || string.IsNullOrWhiteSpace(accessToken))
            throw new InvalidOperationException("Missing 'AdminApiAccessToken' credential for Shopify provider.");

        return (shopDomain, accessToken);
    }
}