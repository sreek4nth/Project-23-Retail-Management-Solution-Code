using BoutiquePOS.Application.Common.Exceptions;
using BoutiquePOS.Domain.Entities.Integrations;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Integrations.InventorySync.RunSync;

public class InventorySync_RunSync_Handler : IRequestHandler<InventorySync_RunSync_Command, InventorySync_RunSync_Response>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICredentialEncryptionService _encryption;
    private readonly IEnumerable<IEcommerceConnector> _connectors;

    public InventorySync_RunSync_Handler(
        IAppDbContext context, ITenantContext tenantContext,
        ICredentialEncryptionService encryption, IEnumerable<IEcommerceConnector> connectors)
    {
        _context = context;
        _tenantContext = tenantContext;
        _encryption = encryption;
        _connectors = connectors;
    }

    public async Task<InventorySync_RunSync_Response> Handle(InventorySync_RunSync_Command request, CancellationToken cancellationToken)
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
            SyncType = SyncType.InventorySync,
            StartedAt = DateTime.UtcNow,
            Status = SyncStatus.Success
        };
        _context.IntegrationSyncLogs.Add(syncLog);

        // Join mapping -> current stock (InventoryStock is Phase 2's table; BoutiquePOS
        // stock always wins, we only ever read it here, never write to it).
        var mappingsWithStock = await (
            from mapping in _context.ExternalProductMappings
            join stock in _context.InventoryStocks on mapping.ProductVariantId equals stock.ProductVariantId
            where mapping.TenantId == tenantId && mapping.IntegrationProviderId == provider.Id
            select new { mapping, stock.QuantityOnHand }
        ).ToListAsync(cancellationToken);

        if (mappingsWithStock.Count == 0)
        {
            syncLog.CompletedAt = DateTime.UtcNow;
            syncLog.Summary = "No mapped variants with stock records - nothing to sync.";
            await _context.SaveChangesAsync(cancellationToken);
            return new InventorySync_RunSync_Response(syncLog.Id, 0, 0, syncLog.Summary);
        }

        var credentials = provider.Credentials.ToDictionary(c => c.CredentialKey, c => _encryption.Decrypt(c.EncryptedValue));

        var updates = mappingsWithStock
            .Select(x => new BoutiquePOS.Domain.Interfaces.InventoryUpdateDto(x.mapping.ExternalVariantId, x.QuantityOnHand))
            .ToList();

        int processed = 0, failed = 0;

        try
        {
            var pushResult = await connector.PushInventoryAsync(credentials, updates, cancellationToken);
            processed = pushResult.SuccessCount;
            failed = pushResult.FailureCount;

            foreach (var error in pushResult.Errors)
            {
                _context.IntegrationErrorLogs.Add(new IntegrationErrorLog
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    IntegrationSyncLogId = syncLog.Id,
                    IntegrationProviderId = provider.Id,
                    ErrorCode = "INVENTORY_PUSH_FAILED",
                    ErrorMessage = error,
                    IsRetryable = true
                });
            }

            foreach (var item in mappingsWithStock)
            {
                item.mapping.LastSyncedAt = DateTime.UtcNow;
            }

            syncLog.Status = failed == 0 ? SyncStatus.Success : (processed == 0 ? SyncStatus.Failed : SyncStatus.PartialSuccess);
            syncLog.Summary = $"{processed} variant(s) synced, {failed} failed.";
        }
        catch (Exception ex)
        {
            syncLog.Status = SyncStatus.Failed;
            syncLog.Summary = "Inventory sync failed: " + ex.Message;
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

        return new InventorySync_RunSync_Response(syncLog.Id, processed, failed, syncLog.Summary ?? string.Empty);
    }
}