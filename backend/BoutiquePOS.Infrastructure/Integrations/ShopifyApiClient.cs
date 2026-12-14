using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace BoutiquePOS.Infrastructure.Integrations;

// Thin wrapper around Shopify's Admin REST API. Kept deliberately minimal —
// only the calls Phase 10 needs (shop info, products, inventory levels, orders).
public class ShopifyApiClient
{
    private readonly HttpClient _httpClient;

    public ShopifyApiClient(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    private static string BaseUrl(string shopDomain) =>
        $"https://{shopDomain}/admin/api/2024-01";

    private void ApplyAuth(HttpRequestMessage request, string accessToken)
    {
        request.Headers.TryAddWithoutValidation("X-Shopify-Access-Token", accessToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    public async Task<(bool Success, string? ShopName, string? Error)> GetShopInfoAsync(
        string shopDomain, string accessToken, CancellationToken ct)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl(shopDomain)}/shop.json");
            ApplyAuth(request, accessToken);
            var response = await _httpClient.SendAsync(request, ct);

            if (!response.IsSuccessStatusCode)
                return (false, null, $"Shopify returned {(int)response.StatusCode}");

            var json = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            var shopName = doc.RootElement.GetProperty("shop").GetProperty("name").GetString();
            return (true, shopName, null);
        }
        catch (Exception ex)
        {
            return (false, null, ex.Message);
        }
    }

    public async Task<string> GetProductsPageAsync(
        string shopDomain, string accessToken, int limit, string? pageInfo, CancellationToken ct)
    {
        var url = $"{BaseUrl(shopDomain)}/products.json?limit={limit}";
        if (!string.IsNullOrEmpty(pageInfo)) url += $"&page_info={pageInfo}";

        var request = new HttpRequestMessage(HttpMethod.Get, url);
        ApplyAuth(request, accessToken);
        var response = await _httpClient.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }

    public async Task<bool> SetInventoryLevelAsync(
        string shopDomain, string accessToken, long inventoryItemId, long locationId,
        int available, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new
        {
            location_id = locationId,
            inventory_item_id = inventoryItemId,
            available
        });

        var request = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl(shopDomain)}/inventory_levels/set.json")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        ApplyAuth(request, accessToken);
        var response = await _httpClient.SendAsync(request, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<string> GetOrdersAsync(
        string shopDomain, string accessToken, DateTime createdAtMin, CancellationToken ct)
    {
        var url = $"{BaseUrl(shopDomain)}/orders.json?status=any&created_at_min={createdAtMin:o}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        ApplyAuth(request, accessToken);
        var response = await _httpClient.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }
}
