using BoutiquePOS.Application.Common.Exceptions;
using BoutiquePOS.Application.Features.Integrations.InventorySync.RunSync;
using BoutiquePOS.Application.Features.Integrations.OrderImport.RunImport;
using BoutiquePOS.Application.Features.Integrations.ProductSync.RunSync;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Integrations.ErrorLogs.Retry;

// Retries a single failed sync item by re-running the sync type it belongs to
// (identified via its parent IntegrationSyncLog). Phase 10 keeps this simple —
// a full re-run rather than a surgical single-item retry — since the connectors'
// sync methods are already idempotent per mapping/order (Rule 12: no overbuilding).
//
// Retry accounting: the original error row's RetryCount is incremented immediately.
// If the re-run genuinely succeeds (ItemsFailed == 0), the original is marked resolved.
// If it fails again, the re-run's own newly-created error log rows (which would
// otherwise be exact duplicates of the same failure) are removed, so the original
// row remains the single source of truth with its RetryCount correctly incremented —
// instead of accumulating a fresh "Retries: 0" row per click.
public class ErrorLogs_Retry_Handler : IRequestHandler<ErrorLogs_Retry_Command, ErrorLogs_Retry_Response>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly IMediator _mediator;

    public ErrorLogs_Retry_Handler(IAppDbContext context, ITenantContext tenantContext, IMediator mediator)
    {
        _context = context;
        _tenantContext = tenantContext;
        _mediator = mediator;
    }

    public async Task<ErrorLogs_Retry_Response> Handle(ErrorLogs_Retry_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var errorLog = await _context.IntegrationErrorLogs
            .Include(e => e.IntegrationSyncLog)
            .FirstOrDefaultAsync(e => e.Id == request.IntegrationErrorLogId && e.TenantId == tenantId, cancellationToken);

        if (errorLog is null)
            throw new NotFoundException("Error log entry not found.");

        if (!errorLog.IsRetryable)
        {
            throw new ValidationException(new[]
            {
                new ValidationFailure("IntegrationErrorLogId", "This error is not marked as retryable.")
            });
        }

        errorLog.RetryCount++;
        await _context.SaveChangesAsync(cancellationToken);

        var syncType = errorLog.IntegrationSyncLog?.SyncType;
        var providerId = errorLog.IntegrationProviderId;

        Guid newSyncLogId;
        int itemsFailed;

        switch (syncType)
        {
            case SyncType.ProductSync:
            {
                var result = await _mediator.Send(new ProductSync_RunSync_Command(providerId), cancellationToken);
                newSyncLogId = result.IntegrationSyncLogId;
                itemsFailed = result.ItemsFailed;
                break;
            }
            case SyncType.InventorySync:
            {
                var result = await _mediator.Send(new InventorySync_RunSync_Command(providerId), cancellationToken);
                newSyncLogId = result.IntegrationSyncLogId;
                itemsFailed = result.ItemsFailed;
                break;
            }
            case SyncType.OrderImport:
            {
                var result = await _mediator.Send(new OrderImport_RunImport_Command(providerId, null), cancellationToken);
                newSyncLogId = result.IntegrationSyncLogId;
                itemsFailed = result.ItemsFailed;
                break;
            }
            default:
                throw new ValidationException(new[]
                {
                    new ValidationFailure("IntegrationErrorLogId", "Unable to determine which sync type to retry for this error.")
                });
        }

        if (itemsFailed == 0)
        {
            // Genuine success — this error is resolved.
            errorLog.ResolvedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(cancellationToken);

            return new ErrorLogs_Retry_Response(true, "Retry succeeded — the sync completed with no failures.");
        }

        // Still failing: the re-run's own new error log rows would just be duplicates
        // of the same underlying problem. Remove them and keep the original row as
        // the single, correctly-incrementing record of this failure.
        var duplicateErrors = await _context.IntegrationErrorLogs
            .Where(e => e.IntegrationSyncLogId == newSyncLogId && e.TenantId == tenantId)
            .ToListAsync(cancellationToken);

        foreach (var duplicate in duplicateErrors)
        {
            _context.IntegrationErrorLogs.Remove(duplicate);
        }

        await _context.SaveChangesAsync(cancellationToken);

        return new ErrorLogs_Retry_Response(false, $"Retry attempted (attempt #{errorLog.RetryCount}) but the sync failed again. See the new sync log entry for details.");
    }
}