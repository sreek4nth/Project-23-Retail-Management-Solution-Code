using MediatR;

namespace BoutiquePOS.Application.Features.Integrations.InventorySync.RunSync;

// Pushes current BoutiquePOS stock (InventoryStock — the same table POS billing and
// stock entry already read/write) out to the external channel for all mapped variants.
// BoutiquePOS inventory is always the source of truth; this sync is one-directional.
public record InventorySync_RunSync_Command(Guid IntegrationProviderId) : IRequest<InventorySync_RunSync_Response>;
