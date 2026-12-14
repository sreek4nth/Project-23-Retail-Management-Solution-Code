using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Interfaces;

// Provider-agnostic contract implemented by ShopifyConnector, WooCommerceConnector, etc.
// Handlers depend on this abstraction, never on a concrete connector, so Phase 11 can add
// providers without touching Application-layer code.
public interface IEcommerceConnector
{
    IntegrationProviderType ProviderType { get; }

    Task<ConnectorTestResult> TestConnectionAsync(
        IReadOnlyDictionary<string, string> credentials,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ExternalProductDto>> FetchProductsAsync(
        IReadOnlyDictionary<string, string> credentials,
        CancellationToken cancellationToken = default);

    Task<ConnectorPushResult> PushInventoryAsync(
        IReadOnlyDictionary<string, string> credentials,
        IEnumerable<InventoryUpdateDto> updates,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ExternalOrderDto>> FetchOrdersAsync(
        IReadOnlyDictionary<string, string> credentials,
        DateTime since,
        CancellationToken cancellationToken = default);
}

public record ConnectorTestResult(bool Success, string? Message);

public record ConnectorPushResult(int SuccessCount, int FailureCount, IReadOnlyList<string> Errors);

public record ExternalProductDto(
    string ExternalProductId,
    string ExternalVariantId,
    string Sku,
    string Title,
    decimal Price);

public record InventoryUpdateDto(
    string ExternalVariantId,
    decimal AvailableQuantity);

public record ExternalOrderDto(
    string ExternalOrderId,
    string ExternalOrderNumber,
    DateTime OrderedAt,
    string? CustomerName,
    string? CustomerPhone,
    decimal TotalAmount,
    string Currency,
    string? PaymentReference,
    string RawPayloadJson,
    IReadOnlyList<ExternalOrderLineDto> Lines);

public record ExternalOrderLineDto(
    string ExternalProductId,
    string ExternalVariantId,
    decimal Quantity,
    decimal UnitPrice);