using BoutiquePOS.Application.Common.Exceptions;
using BoutiquePOS.Domain.Entities.Integrations;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Integrations.ProductSync.RunSync;

public class ProductSync_RunSync_Handler : IRequestHandler<ProductSync_RunSync_Command, ProductSync_RunSync_Response>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICredentialEncryptionService _encryption;
    private readonly IEnumerable<IEcommerceConnector> _connectors;

    public ProductSync_RunSync_Handler(
        IAppDbContext context, ITenantContext tenantContext,
        ICredentialEncryptionService encryption, IEnumerable<IEcommerceConnector> connectors)
    {
        _context = context;
        _tenantContext = tenantContext;
        _encryption = encryption;
        _connectors = connectors;
    }

    public async Task<ProductSync_RunSync_Response> Handle(ProductSync_RunSync_Command request, CancellationToken cancellationToken)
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
            SyncType = SyncType.ProductSync,
            StartedAt = DateTime.UtcNow,
            Status = SyncStatus.Success
        };
        _context.IntegrationSyncLogs.Add(syncLog);

        var mappings = await _context.ExternalProductMappings
            .Where(m => m.TenantId == tenantId && m.IntegrationProviderId == provider.Id)
            .ToListAsync(cancellationToken);

        if (mappings.Count == 0)
        {
            syncLog.CompletedAt = DateTime.UtcNow;
            syncLog.Status = SyncStatus.Success;
            syncLog.Summary = "No product mappings configured — nothing to sync.";
            await _context.SaveChangesAsync(cancellationToken);
            return new ProductSync_RunSync_Response(syncLog.Id, 0, 0, syncLog.Summary);
        }

        var credentials = provider.Credentials.ToDictionary(c => c.CredentialKey, c => _encryption.Decrypt(c.EncryptedValue));

        int processed = 0, failed = 0;

        try
        {
            // Phase 10 confirms products/variants are reachable on the external side by
            // re-fetching the catalog and matching on external SKU — actual field-level
            // push (title/price update) is provider-API-specific and, for Shopify, would
            // extend ShopifyApiClient with a product-update call in a hardening pass.
            var externalProducts = await connector.FetchProductsAsync(credentials, cancellationToken);
            var externalBySku = externalProducts.ToDictionary(p => p.Sku, p => p, StringComparer.OrdinalIgnoreCase);

            foreach (var mapping in mappings)
            {
                if (externalBySku.ContainsKey(mapping.ExternalSku))
                {
                    mapping.SyncStatus = ProductMappingSyncStatus.Synced;
                    mapping.LastSyncedAt = DateTime.UtcNow;
                    processed++;
                }
                else
                {
                    mapping.SyncStatus = ProductMappingSyncStatus.Failed;
                    failed++;

                    _context.IntegrationErrorLogs.Add(new IntegrationErrorLog
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        IntegrationSyncLogId = syncLog.Id,
                        IntegrationProviderId = provider.Id,
                        ErrorCode = "PRODUCT_NOT_FOUND_ON_CHANNEL",
                        ErrorMessage = $"SKU '{mapping.ExternalSku}' was not found on {provider.ProviderType}.",
                        EntityReference = mapping.Id.ToString(),
                        IsRetryable = true
                    });
                }
            }

            syncLog.Status = failed == 0 ? SyncStatus.Success : (processed == 0 ? SyncStatus.Failed : SyncStatus.PartialSuccess);
            syncLog.Summary = $"{processed} product mapping(s) confirmed, {failed} failed.";
        }
        catch (Exception ex)
        {
            syncLog.Status = SyncStatus.Failed;
            syncLog.Summary = "Product sync failed: " + ex.Message;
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

        return new ProductSync_RunSync_Response(syncLog.Id, processed, failed, syncLog.Summary ?? string.Empty);
    }
}
