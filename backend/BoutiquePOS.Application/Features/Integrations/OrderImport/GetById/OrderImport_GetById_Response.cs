using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Application.Features.Integrations.OrderImport.GetById;

public record OrderImport_GetById_Response(
    Guid ExternalOrderId,
    string ExternalOrderNumber,
    string ProviderDisplayName,
    DateTime OrderedAt,
    string? CustomerName,
    string? CustomerPhone,
    decimal TotalAmount,
    string Currency,
    ExternalOrderImportStatus ImportStatus,
    string? PaymentReference,
    List<OrderImport_GetById_LineItem> Items
);

public record OrderImport_GetById_LineItem(
    string ExternalProductId,
    string ExternalVariantId,
    Guid? ProductVariantId,
    bool IsMapped,
    decimal Quantity,
    decimal UnitPrice,
    decimal LineTotal
);

