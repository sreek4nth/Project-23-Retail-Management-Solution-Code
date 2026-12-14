using MediatR;

namespace BoutiquePOS.Application.Features.Integrations.OrderImport.RunImport;

// Imports external orders as ExternalOrder/ExternalOrderItem rows for visibility and
// reconciliation only. Never creates/updates Sale or SaleItem — POS sales data is
// untouched by this operation (Phase 10 validation requirement).
public record OrderImport_RunImport_Command(Guid IntegrationProviderId, DateTime? Since) : IRequest<OrderImport_RunImport_Response>;
