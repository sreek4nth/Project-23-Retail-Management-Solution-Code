using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Application.Features.Integrations.OrderImport.GetAll;

public record OrderImport_GetAll_Response(
    Guid ExternalOrderId,
    string ExternalOrderNumber,
    string ProviderDisplayName,
    DateTime OrderedAt,
    string? CustomerName,
    decimal TotalAmount,
    string Currency,
    ExternalOrderImportStatus ImportStatus,
    string? PaymentReference,
    int LineItemCount
);
