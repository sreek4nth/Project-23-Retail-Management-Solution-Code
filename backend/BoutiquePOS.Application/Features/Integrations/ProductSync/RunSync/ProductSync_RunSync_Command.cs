using MediatR;

namespace BoutiquePOS.Application.Features.Integrations.ProductSync.RunSync;

// Pushes BoutiquePOS product/variant data (name, price) for already-mapped variants
// out to the external channel. It does NOT pull products in as new BoutiquePOS
// products — BoutiquePOS product master stays the source of truth (Rule: Shopify
// must never become the system of record).
public record ProductSync_RunSync_Command(Guid IntegrationProviderId) : IRequest<ProductSync_RunSync_Response>;
