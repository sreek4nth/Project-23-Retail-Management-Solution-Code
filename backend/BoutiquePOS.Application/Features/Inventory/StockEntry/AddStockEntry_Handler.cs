// Phase 8 change: accepts optional SupplierId; validates it belongs to current tenant before assigning.
// No purchase order logic is introduced. All existing stock entry behaviour is preserved.

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Units;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Inventory.StockEntry;

public static class StockEntryErrors
{
    public const string Invalid     = "stock_entry_invalid";
    public const string KeyConflict = "operation_key_conflict";
}

public class AddStockEntry_Handler : IRequestHandler<AddStockEntry_Command, Result<AddStockEntry_Response>>
{
    public const string OperationTypeName = "StockEntry";   // W6-0a

    private readonly IAppDbContext       _db;
    private readonly ITenantContext      _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService    _audit;

    public AddStockEntry_Handler(
        IAppDbContext db,
        ITenantContext tenant,
        ICurrentUserContext user,
        IAuditLogService audit)
    {
        _db     = db;
        _tenant = tenant;
        _user   = user;
        _audit  = audit;
    }

    public async Task<Result<AddStockEntry_Response>> Handle(
        AddStockEntry_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        // W6-0a (GAP-W6-003): a key is required, as for goods receipts (W3-1). A retry after a lost answer or a
        // second press returns the first entry; it never adds the stock again.
        var key = request.OperationKey?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > 64)
            return Result<AddStockEntry_Response>.Failure("An Idempotency-Key header (up to 64 characters) is required.", StockEntryErrors.Invalid);

        // Validate product variant belongs to this tenant
        var variant = await _db.ProductVariants
            .Include(v => v.Product)
            .FirstOrDefaultAsync(
                v => v.Id == request.ProductVariantId && v.Product.TenantId == tenantId,
                cancellationToken);

        if (variant is null)
            return Result<AddStockEntry_Response>.Failure("Product variant not found.");

        // W1 slice 6c: a quantity typed in another unit is converted exactly to the base unit.
        var lineUnit = await LineUnits.ResolveAsync(_db, tenantId, request.ProductVariantId,
            request.UnitId, request.EnteredQuantity, request.Quantity, cancellationToken);
        if (lineUnit.Error is not null)
            return Result<AddStockEntry_Response>.Failure(lineUnit.Error, "INVALID_UNIT_QUANTITY");
        request.Quantity = lineUnit.BaseQuantity; // everything below works in the base unit, as before

        // Phase 8 - validate supplier when provided
        if (request.SupplierId.HasValue)
        {
            var supplierExists = await _db.Suppliers
                .AnyAsync(s => s.Id == request.SupplierId.Value && s.TenantId == tenantId && s.IsActive, cancellationToken);

            if (!supplierExists)
                return Result<AddStockEntry_Response>.Failure("Supplier not found or is inactive for this tenant.");
        }

        // W6-0a: claim the key in the same transaction as the entry. A second request with the key waits here until
        // the first one commits, then gets its stored result.
        var fingerprint = Fingerprint(request);
        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(cancellationToken) : null;
        var claimed = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO posted_operations (""Id"", ""CreatedAt"", ""TenantId"", ""OperationKey"", ""OperationType"", ""RequestFingerprint"", ""ResponseJson"")
            VALUES ({Guid.NewGuid()}, {DateTime.UtcNow}, {tenantId}, {key}, {OperationTypeName}, {fingerprint}, {string.Empty})
            ON CONFLICT (""TenantId"", ""OperationKey"") DO NOTHING", cancellationToken);
        if (claimed == 0)
        {
            var existing = await _db.PostedOperations.AsNoTracking()
                .Where(o => o.TenantId == tenantId && o.OperationKey == key)
                .Select(o => new { o.OperationType, o.RequestFingerprint, o.ResponseJson })
                .FirstAsync(cancellationToken);
            if (existing.OperationType != OperationTypeName || existing.RequestFingerprint != fingerprint)
                return Result<AddStockEntry_Response>.Failure("This Idempotency-Key was already used with a different request.", StockEntryErrors.KeyConflict);
            var replay = JsonSerializer.Deserialize<AddStockEntry_Response>(existing.ResponseJson)
                ?? throw new InvalidOperationException("Stored stock entry result could not be read.");
            replay.IsReplay = true;
            return Result<AddStockEntry_Response>.Success(replay);
        }

        // W6-0a: two entries for the same item wait for each other, so neither quantity is lost.
        await _db.InventoryStocks
            .FromSqlRaw("SELECT * FROM inventory_stocks WHERE \"TenantId\" = {0} AND \"ProductVariantId\" = {1} FOR UPDATE", tenantId, request.ProductVariantId)
            .ToListAsync(cancellationToken);

        // Create stock entry
        var entry = new Domain.Entities.Inventory.StockEntry
        {
            TenantId          = tenantId,
            ProductVariantId  = request.ProductVariantId,
            Quantity          = request.Quantity,
            CostPrice         = request.CostPrice,
            ReferenceNumber   = request.ReferenceNumber,
            EntryDate         = request.EntryDate,
            Notes             = request.Notes,
            CreatedByUserId   = _user.UserId,
            SupplierId        = request.SupplierId,   // Phase 8
            EnteredUnitCode   = lineUnit.Snapshot?.Code,            // W1 slice 6c
            EnteredUnitFactor = lineUnit.Snapshot?.Factor,
            EnteredQuantity   = lineUnit.Snapshot?.EnteredQuantity,
            CreatedAt         = DateTime.UtcNow,
        };

        _db.StockEntries.Add(entry);

        // Update or create inventory stock
        var stock = await _db.InventoryStocks
            .FirstOrDefaultAsync(
                s => s.ProductVariantId == request.ProductVariantId && s.TenantId == tenantId,
                cancellationToken);

        // C4 final run (G-22, Part C Golden Day): the entered cost feeds the moving
        // weighted average, same formula as a goods receipt (ADR-001). Before this,
        // stock entered here had no AverageCost, so a later receipt averaged it in
        // at 0 (Golden Day: 10 @ 60 + 5 @ 66 gave 22 instead of 62). If stock
        // already on hand has an unknown cost, the average stays unknown - the
        // entered cost is never mixed with an invented 0.
        decimal quantityBefore;
        decimal? ledgerUnitCost = request.CostPrice;
        if (stock is null)
        {
            quantityBefore = 0;
            stock = new InventoryStock
            {
                TenantId         = tenantId,
                ProductVariantId = request.ProductVariantId,
                QuantityOnHand   = request.Quantity,
                AverageCost      = request.CostPrice,
                TotalCostValue   = request.Quantity * request.CostPrice,
                LastUpdatedAt    = DateTime.UtcNow,
                CreatedAt        = DateTime.UtcNow,
            };
            _db.InventoryStocks.Add(stock);
        }
        else
        {
            quantityBefore = stock.QuantityOnHand;
            var newQty = stock.QuantityOnHand + request.Quantity;
            if (stock.QuantityOnHand <= 0m || stock.AverageCost.HasValue)
            {
                var oldValue = stock.QuantityOnHand > 0m ? stock.QuantityOnHand * stock.AverageCost!.Value : 0m;
                var newValue = oldValue + request.Quantity * request.CostPrice;
                stock.AverageCost    = newQty > 0m ? newValue / newQty : request.CostPrice;
                stock.TotalCostValue = newValue;
            }
            else
            {
                ledgerUnitCost = null;   // existing stock has unknown cost: keep it unknown
            }
            stock.QuantityOnHand  = newQty;
            stock.LastUpdatedAt   = DateTime.UtcNow;
            stock.UpdatedAt       = DateTime.UtcNow;
        }

        // Append ledger row
        var ledger = new InventoryLedger
        {
            TenantId         = tenantId,
            ProductVariantId = request.ProductVariantId,
            MovementType     = MovementType.StockEntry,
            ReferenceId      = entry.Id,
            QuantityBefore   = quantityBefore,
            QuantityChange   = request.Quantity,
            QuantityAfter    = quantityBefore + request.Quantity,
            UnitCost         = ledgerUnitCost,
            CostDelta        = ledgerUnitCost.HasValue ? request.Quantity * ledgerUnitCost.Value : null,
            Reason           = "Stock entry",
            OccurredAt       = DateTime.UtcNow,
            CreatedAt        = DateTime.UtcNow,
        };
        _db.InventoryLedger.Add(ledger);

        await _db.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(
            AuditAction.StockEntryAdded,
            nameof(Domain.Entities.Inventory.StockEntry),
            $"Stock entry: {request.Quantity} units of {variant.Sku} at Rs.{request.CostPrice}.",
            entry.Id,
            cancellationToken);

        var response = new AddStockEntry_Response
        {
            StockEntryId          = entry.Id,
            ProductVariantId      = entry.ProductVariantId,
            Quantity              = entry.Quantity,
            CostPrice             = entry.CostPrice,
            ReferenceNumber       = entry.ReferenceNumber,
            EntryDate             = entry.EntryDate,
            UpdatedQuantityOnHand = (int)stock.QuantityOnHand,
            CreatedAt             = entry.CreatedAt,
        };

        // W6-0a: keep the result for a replay, in the same transaction as the entry.
        await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE posted_operations SET ""ResponseJson"" = {JsonSerializer.Serialize(response)}, ""UpdatedAt"" = {DateTime.UtcNow}
            WHERE ""TenantId"" = {tenantId} AND ""OperationKey"" = {key}", cancellationToken);
        if (tx is not null)
            await tx.CommitAsync(cancellationToken);

        return Result<AddStockEntry_Response>.Success(response);
    }

    private static string Fingerprint(AddStockEntry_Command r)
    {
        var sb = new StringBuilder();
        sb.Append(r.ProductVariantId.ToString("D")).Append('|')
          .Append(r.Quantity.ToString(CultureInfo.InvariantCulture)).Append('|')
          .Append(r.EnteredQuantity?.ToString(CultureInfo.InvariantCulture) ?? "-").Append('|')
          .Append(r.UnitId?.ToString("D") ?? "-").Append('|')
          .Append(r.CostPrice.ToString("0.####", CultureInfo.InvariantCulture)).Append('|')
          .Append(r.EntryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|')
          .Append(r.SupplierId?.ToString("D") ?? "-").Append('|')
          .Append(JsonSerializer.Serialize(r.ReferenceNumber?.Trim())).Append('|')
          .Append(JsonSerializer.Serialize(r.Notes?.Trim()));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
}