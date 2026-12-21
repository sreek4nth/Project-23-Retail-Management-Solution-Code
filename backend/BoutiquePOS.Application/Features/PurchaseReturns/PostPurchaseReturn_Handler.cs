using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.PurchaseReturns;

public class PostPurchaseReturn_Handler
    : IRequestHandler<PostPurchaseReturn_Command, Result<PostPurchaseReturn_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IPasswordHasher _hasher;
    private readonly IAuditLogService _audit;

    private const string OperationTypeName = "PostPurchaseReturn";
    private const int MaxFailedAttempts = 5;
    private const int LockoutMinutes = 15;

    public PostPurchaseReturn_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user,
        IPasswordHasher hasher, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _hasher = hasher; _audit = audit;
    }

    public async Task<Result<PostPurchaseReturn_Response>> Handle(
        PostPurchaseReturn_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        // C4 final run, G-04 (maintainer decision 09 Dec 2026): purchase returns are
        // Owner/Manager only (API policy, G-05; repeated here) and need the ADR-003
        // Purpose=PurchaseReturn manager approval.
        if (!RoleNames.IsManagerOrAbove(_user.Role))
            return Result<PostPurchaseReturn_Response>.Failure("Only an owner or manager can post a purchase return.", "forbidden");
        if (request.Lines.Count == 0)
            return Result<PostPurchaseReturn_Response>.Failure("A purchase return must have at least one line.");
        if (string.IsNullOrWhiteSpace(request.Reason))
            return Result<PostPurchaseReturn_Response>.Failure("Reason is required.");
        if (request.Lines.Select(l => l.LineNumber).Distinct().Count() != request.Lines.Count)
            return Result<PostPurchaseReturn_Response>.Failure("Line numbers must be unique within the return.");

        var supplier = await _db.Suppliers
            .FirstOrDefaultAsync(s => s.Id == request.SupplierId && s.TenantId == tenantId, cancellationToken);
        if (supplier is null)
            return Result<PostPurchaseReturn_Response>.Failure("Supplier not found.");

        // Generate next ReturnNumber per tenant
        var existingCount = await _db.PurchaseReturns.CountAsync(r => r.TenantId == tenantId, cancellationToken);
        var returnNumber = $"PRN-{(existingCount + 1):D4}";
        while (await _db.PurchaseReturns.AnyAsync(r => r.TenantId == tenantId && r.ReturnNumber == returnNumber, cancellationToken))
        {
            existingCount++;
            returnNumber = $"PRN-{(existingCount + 1):D4}";
        }

        var returnEntity = new PurchaseReturn
        {
            TenantId = tenantId,
            SupplierId = request.SupplierId,
            GoodsReceiptId = request.GoodsReceiptId,
            SupplierBillId = request.SupplierBillId,
            ReturnNumber = returnNumber,
            ReturnDate = request.ReturnDate,
            Reason = request.Reason.Trim(),
            State = PurchaseReturnState.Posted,
            PostedAt = DateTime.UtcNow,
            PostedByUserId = _user.UserId,
            CreatedAt = DateTime.UtcNow,
        };

        var responseLines = new List<PostPurchaseReturn_LineResult>();
        decimal totalQty = 0m, totalCost = 0m;

        // Manager approval (ADR-003 Purpose = PurchaseReturn): email + PIN, same rules
        // as the other approval flows (C4 NEW-5 shop scope; lockout after 5 failures).
        var manager = await _db.Users.FirstOrDefaultAsync(
            u => u.Email == request.ManagerEmail && u.IsActive && u.TenantId == tenantId, cancellationToken);
        if (manager is null)
            return Result<PostPurchaseReturn_Response>.Failure("Manager not found.");
        if (manager.Role != UserRole.StoreManager && manager.Role != UserRole.BoutiqueOwner && manager.Role != UserRole.SuperAdmin)
            return Result<PostPurchaseReturn_Response>.Failure("This user cannot approve. Only managers and owners can.");
        if (manager.LockedUntil.HasValue && manager.LockedUntil.Value > DateTime.UtcNow)
            return Result<PostPurchaseReturn_Response>.Failure(
                $"Manager account is locked. Try again in {(int)Math.Ceiling((manager.LockedUntil.Value - DateTime.UtcNow).TotalMinutes)} minute(s).");
        if (string.IsNullOrWhiteSpace(manager.PinHash))
            return Result<PostPurchaseReturn_Response>.Failure("Manager has not set a PIN.");
        if (!_hasher.Verify(request.Pin ?? string.Empty, manager.PinHash))
        {
            manager.FailedLoginCount += 1;
            if (manager.FailedLoginCount >= MaxFailedAttempts)
            {
                manager.LockedUntil = DateTime.UtcNow.AddMinutes(LockoutMinutes);
                manager.FailedLoginCount = 0;
            }
            await _db.SaveChangesAsync(cancellationToken);
            return Result<PostPurchaseReturn_Response>.Failure("Invalid PIN.");
        }
        if (manager.FailedLoginCount > 0 || manager.LockedUntil.HasValue)
        {
            manager.FailedLoginCount = 0;
            manager.LockedUntil = null;
        }

        var tx = _db.Database.CurrentTransaction is null
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;

        try
        {
            // Idempotency claim (same pattern as supplier payments / exchanges): a
            // retried request replays the first response instead of returning twice.
            var operationKey = string.IsNullOrWhiteSpace(request.OperationKey) ? null : request.OperationKey.Trim();
            var fingerprint = operationKey is null ? string.Empty : ComputeFingerprint(request);
            if (operationKey is not null)
            {
                var claimed = await _db.Database.ExecuteSqlInterpolatedAsync($@"
                    INSERT INTO posted_operations (""Id"", ""CreatedAt"", ""TenantId"", ""OperationKey"", ""OperationType"", ""RequestFingerprint"", ""ResponseJson"")
                    VALUES ({Guid.NewGuid()}, {DateTime.UtcNow}, {tenantId}, {operationKey}, {OperationTypeName}, {fingerprint}, {string.Empty})
                    ON CONFLICT (""TenantId"", ""OperationKey"") DO NOTHING", cancellationToken);
                if (claimed == 0)
                {
                    var existing = await _db.PostedOperations.AsNoTracking()
                        .Where(o => o.TenantId == tenantId && o.OperationKey == operationKey)
                        .Select(o => new { o.OperationType, o.RequestFingerprint, o.ResponseJson })
                        .FirstAsync(cancellationToken);
                    if (tx is not null) await tx.RollbackAsync(cancellationToken);
                    if (existing.OperationType != OperationTypeName || existing.RequestFingerprint != fingerprint)
                        return Result<PostPurchaseReturn_Response>.Failure(
                            "This Idempotency-Key was already used with a different request.", "operation_key_conflict");
                    if (string.IsNullOrEmpty(existing.ResponseJson))
                        throw new InvalidOperationException("Stored response for this operation key is empty.");
                    var replay = JsonSerializer.Deserialize<PostPurchaseReturn_Response>(existing.ResponseJson)
                        ?? throw new InvalidOperationException("Stored response for this operation key could not be read.");
                    replay.IsReplay = true;
                    return Result<PostPurchaseReturn_Response>.Success(replay);
                }
            }

            // Quantities already taken by earlier lines of THIS request per receipt
            // line, so one request cannot over-return a line either.
            var requestedByGrLine = new Dictionary<Guid, decimal>();

            foreach (var input in request.Lines.OrderBy(l => l.LineNumber))
            {
                if (input.ReturnedQuantity <= 0m)
                {
                    if (tx is not null) await tx.RollbackAsync(cancellationToken);
                    return Result<PostPurchaseReturn_Response>.Failure(
                        $"Line {input.LineNumber}: returned quantity must be greater than zero.");
                }
                if (decimal.Round(input.ReturnedQuantity, 3) != input.ReturnedQuantity)
                {
                    if (tx is not null) await tx.RollbackAsync(cancellationToken);
                    return Result<PostPurchaseReturn_Response>.Failure(
                        $"Line {input.LineNumber}: returned quantity cannot have more than 3 decimal places.");
                }

                // Receipt reference checks + remaining eligible quantity (G-04). The
                // receipt line is locked so two concurrent returns of it serialize.
                if (input.GoodsReceiptLineItemId.HasValue)
                {
                    var grLineId = input.GoodsReceiptLineItemId.Value;
                    var locked = await _db.GoodsReceiptLineItems
                        .FromSqlRaw("SELECT * FROM goods_receipt_line_items WHERE \"Id\" = {0} AND \"TenantId\" = {1} FOR UPDATE", grLineId, tenantId)
                        .IgnoreQueryFilters()
                        .FirstOrDefaultAsync(cancellationToken);
                    var info = locked is null ? null : await _db.GoodsReceiptLineItems
                        .Where(g => g.Id == grLineId)
                        .Select(g => new { g.GoodsReceiptId, ReceivedQuantity = g.ReceivedQuantity + g.FreeQuantity, g.GoodsReceipt.PurchaseOrder.SupplierId, g.PurchaseOrderLineItem.ProductVariantId })
                        .FirstOrDefaultAsync(cancellationToken);
                    if (info is null)
                    {
                        if (tx is not null) await tx.RollbackAsync(cancellationToken);
                        return Result<PostPurchaseReturn_Response>.Failure($"Line {input.LineNumber}: goods receipt line not found.");
                    }
                    if (info.SupplierId != request.SupplierId)
                    {
                        if (tx is not null) await tx.RollbackAsync(cancellationToken);
                        return Result<PostPurchaseReturn_Response>.Failure($"Line {input.LineNumber}: that goods receipt is from a different supplier.");
                    }
                    if (info.ProductVariantId != input.ProductVariantId)
                    {
                        if (tx is not null) await tx.RollbackAsync(cancellationToken);
                        return Result<PostPurchaseReturn_Response>.Failure($"Line {input.LineNumber}: product does not match the goods receipt line.");
                    }
                    if (request.GoodsReceiptId.HasValue && info.GoodsReceiptId != request.GoodsReceiptId.Value)
                    {
                        if (tx is not null) await tx.RollbackAsync(cancellationToken);
                        return Result<PostPurchaseReturn_Response>.Failure($"Line {input.LineNumber}: line does not belong to the selected goods receipt.");
                    }

                    var alreadyReturned = await _db.PurchaseReturnLineItems
                        .Where(l => l.GoodsReceiptLineItemId == grLineId && l.PurchaseReturn.State == PurchaseReturnState.Posted)
                        .SumAsync(l => (decimal?)l.ReturnedQuantity, cancellationToken) ?? 0m;
                    requestedByGrLine.TryGetValue(grLineId, out var earlier);
                    var eligible = info.ReceivedQuantity - alreadyReturned - earlier;
                    if (input.ReturnedQuantity > eligible)
                    {
                        if (tx is not null) await tx.RollbackAsync(cancellationToken);
                        return Result<PostPurchaseReturn_Response>.Failure(
                            $"Line {input.LineNumber}: only {Math.Max(eligible, 0m):0.###} of the {info.ReceivedQuantity:0.###} received can still be returned ({alreadyReturned:0.###} already returned).",
                            "return_exceeds_eligible");
                    }
                    requestedByGrLine[grLineId] = earlier + input.ReturnedQuantity;
                }

                // Three-tier cost resolution per ADR 003 section 4.
                decimal unitCost;
                bool isEstimated;
                string? estimatedReason;

                var grLine = input.GoodsReceiptLineItemId.HasValue
                    ? await _db.GoodsReceiptLineItems
                        .FirstOrDefaultAsync(g => g.Id == input.GoodsReceiptLineItemId.Value, cancellationToken)
                    : null;

                // Lock the stock row; a return cannot take stock the shop does not hold.
                var stock = await _db.InventoryStocks
                    .FromSqlRaw("SELECT * FROM inventory_stocks WHERE \"ProductVariantId\" = {0} AND \"TenantId\" = {1} FOR UPDATE", input.ProductVariantId, tenantId)
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(cancellationToken);
                // The row is tracked, so earlier lines of this request for the same
                // product are already deducted from QuantityOnHand here.
                if (stock is null || stock.QuantityOnHand < input.ReturnedQuantity)
                {
                    if (tx is not null) await tx.RollbackAsync(cancellationToken);
                    return Result<PostPurchaseReturn_Response>.Failure(
                        $"Line {input.LineNumber}: only {Math.Max(stock?.QuantityOnHand ?? 0m, 0m):0.###} in stock - cannot return {input.ReturnedQuantity:0.###}.",
                        "insufficient_stock");
                }

                if (grLine is not null)
                {
                    unitCost = grLine.ActualCostPrice;
                    isEstimated = false;
                    estimatedReason = null;
                }
                else if (stock is not null && stock.AverageCost.HasValue && stock.AverageCost.Value > 0m)
                {
                    unitCost = stock.AverageCost.Value;
                    isEstimated = true;
                    estimatedReason = "Original receipt cost untraceable; estimated from current AverageCost";
                }
                else
                {
                    unitCost = 0m;
                    isEstimated = true;
                    estimatedReason = "No traceable cost; zero recorded for audit";
                }

                var costValue = Math.Round(input.ReturnedQuantity * unitCost, 2, MidpointRounding.AwayFromZero);
                totalQty += input.ReturnedQuantity;
                totalCost += costValue;

                var line = new PurchaseReturnLineItem
                {
                    TenantId = tenantId,
                    PurchaseReturnId = returnEntity.Id,
                    LineNumber = input.LineNumber,
                    ProductVariantId = input.ProductVariantId,
                    GoodsReceiptLineItemId = input.GoodsReceiptLineItemId,
                    ReturnedQuantity = input.ReturnedQuantity,
                    UnitCost = unitCost,
                    CostValue = costValue,
                    IsEstimated = isEstimated,
                    EstimatedReason = estimatedReason,
                    CreatedAt = DateTime.UtcNow,
                };
                returnEntity.Lines.Add(line);
                _db.PurchaseReturnLineItems.Add(line);

                // Decrement stock and write inventory ledger row (stock checked above).
                {
                    var qtyBefore = stock.QuantityOnHand;
                    stock.QuantityOnHand -= input.ReturnedQuantity;
                    if (stock.TotalCostValue.HasValue)
                    {
                        stock.TotalCostValue -= costValue;
                        if (stock.TotalCostValue.Value < 0m) stock.TotalCostValue = 0m;
                    }
                    // Preserve the Phase A invariant: QuantityOnHand x AverageCost == TotalCostValue.
                    stock.AverageCost = stock.QuantityOnHand > 0m
                        ? (stock.TotalCostValue ?? 0m) / stock.QuantityOnHand
                        : 0m;
                    stock.LastUpdatedAt = DateTime.UtcNow;
                    stock.UpdatedAt = DateTime.UtcNow;

                    _db.InventoryLedger.Add(new InventoryLedger
                    {
                        TenantId = tenantId,
                        ProductVariantId = input.ProductVariantId,
                        MovementType = MovementType.PurchaseReturn,
                        ReferenceId = line.Id,
                        QuantityBefore = qtyBefore,
                        QuantityChange = -input.ReturnedQuantity,
                        QuantityAfter = stock.QuantityOnHand,
                        UnitCost = unitCost,
                        CostDelta = -costValue,
                        Reason = $"Purchase return {returnNumber}",
                        CreatedByUserId = _user.UserId,
                        OccurredAt = DateTime.UtcNow,
                        CreatedAt = DateTime.UtcNow,
                    });
                }

                responseLines.Add(new PostPurchaseReturn_LineResult
                {
                    LineNumber = input.LineNumber,
                    ReturnedQuantity = input.ReturnedQuantity,
                    UnitCost = unitCost,
                    CostValue = costValue,
                    IsEstimated = isEstimated,
                    EstimatedReason = estimatedReason,
                });
            }

            returnEntity.TotalQuantity = totalQty;
            returnEntity.TotalCostValue = totalCost;

            // Credit supplier payable.
            _db.SupplierLedgers.Add(new SupplierLedger
            {
                TenantId = tenantId,
                SupplierId = returnEntity.SupplierId,
                MovementType = SupplierLedgerMovementType.PurchaseReturnCredit,
                ReferenceId = returnEntity.Id,
                AmountDelta = -totalCost,
                BalanceAfter = 0m,
                Reason = $"Purchase return {returnNumber}",
                CreatedByUserId = _user.UserId,
                OccurredAt = DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow,
            });

            _db.PurchaseReturns.Add(returnEntity);

            // ADR-003 approval record: consumed Purpose=PurchaseReturn token bound to this return.
            var now = DateTime.UtcNow;
            _db.ApprovalTokens.Add(new ApprovalToken
            {
                TenantId = tenantId,
                CashierUserId = _user.UserId,
                ManagerUserId = manager.Id,
                Purpose = ApprovalPurpose.PurchaseReturn,
                ReferenceEntityType = "PurchaseReturn",
                ReferenceEntityId = returnEntity.Id,
                IssuedAt = now,
                ExpiresAt = now.AddSeconds(60),
                ConsumedAt = now,
                ApprovedPayloadHash = ComputePayloadHash(request),
            });

            _audit.LogInTransaction(AuditAction.PurchaseReturnPosted, "PurchaseReturn",
                $"Purchase return {returnNumber} to supplier {request.SupplierId}: {totalQty:0.###} unit(s), cost {totalCost:0.00}; approved by {manager.FullName}. Reason: {request.Reason.Trim()}",
                returnEntity.Id);

            var responseForStore = BuildResponse(returnEntity, responseLines);
            if (operationKey is not null)
            {
                var stored = await _db.Database.ExecuteSqlInterpolatedAsync($@"
                    UPDATE posted_operations
                    SET ""ResponseJson"" = {JsonSerializer.Serialize(responseForStore)}, ""UpdatedAt"" = {DateTime.UtcNow}
                    WHERE ""TenantId"" = {tenantId} AND ""OperationKey"" = {operationKey}", cancellationToken);
                if (stored != 1)
                    throw new InvalidOperationException("Operation key row was not found when storing the response.");
            }

            await _db.SaveChangesAsync(cancellationToken);
            if (tx is not null) await tx.CommitAsync(cancellationToken);
        }
        catch
        {
            if (tx is not null) await tx.RollbackAsync(cancellationToken);
            throw;
        }

        return Result<PostPurchaseReturn_Response>.Success(BuildResponse(returnEntity, responseLines));
    }

    private static PostPurchaseReturn_Response BuildResponse(PurchaseReturn r, List<PostPurchaseReturn_LineResult> lines) => new()
    {
        PurchaseReturnId = r.Id,
        ReturnNumber = r.ReturnNumber,
        State = r.State.ToString(),
        TotalQuantity = r.TotalQuantity,
        TotalCostValue = r.TotalCostValue,
        Lines = lines,
    };

    private static string Canonical(PostPurchaseReturn_Command r)
    {
        var sb = new StringBuilder();
        sb.Append("sup=").Append(r.SupplierId.ToString("D")).Append('|');
        sb.Append("gr=").Append(r.GoodsReceiptId?.ToString("D") ?? "null").Append('|');
        sb.Append("bill=").Append(r.SupplierBillId?.ToString("D") ?? "null").Append('|');
        sb.Append("date=").Append(r.ReturnDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|');
        sb.Append("reason=").Append(JsonSerializer.Serialize(r.Reason?.Trim())).Append('|');
        foreach (var l in r.Lines.OrderBy(l => l.LineNumber))
            sb.Append("line=").Append(l.LineNumber).Append(',').Append(l.ProductVariantId.ToString("D")).Append(',')
              .Append(l.GoodsReceiptLineItemId?.ToString("D") ?? "null").Append(',')
              .Append(l.ReturnedQuantity.ToString("0.###", CultureInfo.InvariantCulture)).Append('|');
        return sb.ToString();
    }

    // posted_operations.RequestFingerprint is varchar(64): SHA-256 hex.
    private static string ComputeFingerprint(PostPurchaseReturn_Command r) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Canonical(r))));

    // ADR-003 approval payload binding for the Purpose=PurchaseReturn token.
    private static string ComputePayloadHash(PostPurchaseReturn_Command r) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("PurchaseReturn|v1|" + Canonical(r)))).ToLowerInvariant();
}
