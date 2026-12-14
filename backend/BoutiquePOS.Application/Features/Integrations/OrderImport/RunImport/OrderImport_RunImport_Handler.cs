using BoutiquePOS.Application.Common.Exceptions;
using BoutiquePOS.Domain.Entities.Integrations;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Integrations.OrderImport.RunImport;

public class OrderImport_RunImport_Handler : IRequestHandler<OrderImport_RunImport_Command, OrderImport_RunImport_Response>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICredentialEncryptionService _encryption;
    private readonly IEnumerable<IEcommerceConnector> _connectors;

    public OrderImport_RunImport_Handler(
        IAppDbContext context, ITenantContext tenantContext,
        ICredentialEncryptionService encryption, IEnumerable<IEcommerceConnector> connectors)
    {
        _context = context;
        _tenantContext = tenantContext;
        _encryption = encryption;
        _connectors = connectors;
    }

    public async Task<OrderImport_RunImport_Response> Handle(OrderImport_RunImport_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var provider = await _context.IntegrationProviders
            .Include(p => p.Credentials)
            .FirstOrDefaultAsync(p => p.Id == request.IntegrationProviderId && p.TenantId == tenantId, cancellationToken);
        if (provider is null)
            throw new NotFoundException("Integration provider not found.");

        var connector = _connectors.FirstOrDefault(c => c.ProviderType == provider.ProviderType);
        if (connector is null)
        {
            throw new ValidationException(new[]
            {
                new ValidationFailure("ProviderType", $"No connector registered for '{provider.ProviderType}'.")
            });
        }

        var syncLog = new IntegrationSyncLog
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            IntegrationProviderId = provider.Id,
            SyncType = SyncType.OrderImport,
            StartedAt = DateTime.UtcNow,
            Status = SyncStatus.Success
        };
        _context.IntegrationSyncLogs.Add(syncLog);

        var since = request.Since ?? DateTime.UtcNow.AddDays(-7);
        var credentials = provider.Credentials.ToDictionary(c => c.CredentialKey, c => _encryption.Decrypt(c.EncryptedValue));

        int processed = 0, failed = 0;

        try
        {
            var externalOrders = await connector.FetchOrdersAsync(credentials, since, cancellationToken);

            // Existing external order ids for this provider, to skip duplicates
            // (unique index also enforces this at the DB level as a second line of defense).
            var existingIds = await _context.ExternalOrders
                .Where(o => o.TenantId == tenantId && o.IntegrationProviderId == provider.Id)
                .Select(o => o.ExternalOrderId)
                .ToListAsync(cancellationToken);
            var existingSet = existingIds.ToHashSet();

            // Mapping lookup so imported line items can be resolved to BoutiquePOS variants
            // where possible; unmapped lines are stored with ProductVariantId = null.
            var mappingByExternalVariant = await _context.ExternalProductMappings
                .Where(m => m.TenantId == tenantId && m.IntegrationProviderId == provider.Id)
                .ToDictionaryAsync(m => m.ExternalVariantId, m => m.ProductVariantId, cancellationToken);

            foreach (var externalOrder in externalOrders)
            {
                if (existingSet.Contains(externalOrder.ExternalOrderId))
                    continue; // already imported

                try
                {
                    var order = new ExternalOrder
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        IntegrationProviderId = provider.Id,
                        ExternalOrderId = externalOrder.ExternalOrderId,
                        ExternalOrderNumber = externalOrder.ExternalOrderNumber,
                        OrderedAt = externalOrder.OrderedAt,
                        CustomerName = externalOrder.CustomerName,
                        CustomerPhone = externalOrder.CustomerPhone,
                        TotalAmount = externalOrder.TotalAmount,
                        Currency = externalOrder.Currency,
                        ImportStatus = ExternalOrderImportStatus.Imported,
                        PaymentReference = externalOrder.PaymentReference,
                        RawPayloadSnapshot = externalOrder.RawPayloadJson
                    };

                    foreach (var line in externalOrder.Lines)
                    {
                        mappingByExternalVariant.TryGetValue(line.ExternalVariantId, out var productVariantId);

                        order.Items.Add(new ExternalOrderItem
                        {
                            Id = Guid.NewGuid(),
                            TenantId = tenantId,
                            ExternalOrderId = order.Id,
                            ExternalProductId = line.ExternalProductId,
                            ExternalVariantId = line.ExternalVariantId,
                            ProductVariantId = productVariantId == Guid.Empty ? null : productVariantId,
                            Quantity = line.Quantity,
                            UnitPrice = line.UnitPrice,
                            LineTotal = line.Quantity * line.UnitPrice
                        });
                    }

                    _context.ExternalOrders.Add(order);
                    processed++;
                }
                catch (Exception ex)
                {
                    failed++;
                    _context.IntegrationErrorLogs.Add(new IntegrationErrorLog
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        IntegrationSyncLogId = syncLog.Id,
                        IntegrationProviderId = provider.Id,
                        ErrorCode = "ORDER_IMPORT_FAILED",
                        ErrorMessage = ex.Message,
                        EntityReference = externalOrder.ExternalOrderId,
                        IsRetryable = true
                    });
                }
            }

            syncLog.Status = failed == 0 ? SyncStatus.Success : (processed == 0 ? SyncStatus.Failed : SyncStatus.PartialSuccess);
            syncLog.Summary = $"{processed} order(s) imported, {failed} failed, since {since:u}.";
        }
        catch (Exception ex)
        {
            syncLog.Status = SyncStatus.Failed;
            syncLog.Summary = "Order import failed: " + ex.Message;
            _context.IntegrationErrorLogs.Add(new IntegrationErrorLog
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                IntegrationSyncLogId = syncLog.Id,
                IntegrationProviderId = provider.Id,
                ErrorCode = "CONNECTOR_ERROR",
                ErrorMessage = ex.Message,
                IsRetryable = true
            });
        }

        syncLog.ItemsProcessed = processed;
        syncLog.ItemsFailed = failed;
        syncLog.CompletedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);

        return new OrderImport_RunImport_Response(syncLog.Id, processed, failed, syncLog.Summary ?? string.Empty);
    }
}
