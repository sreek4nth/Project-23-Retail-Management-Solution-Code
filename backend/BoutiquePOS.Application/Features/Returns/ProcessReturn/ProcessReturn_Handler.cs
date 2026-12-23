using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Returns.Common;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Application.Common.Shifts;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BoutiquePOS.Application.Features.Returns.ProcessReturn;

// -- Input shapes -----------------------------------------------------------

public class ReturnItemInput
{
    public Guid SaleItemId { get; set; }
    public decimal ReturnQuantity { get; set; }

    // C4 final run (D.4, ADR-003 "sale return with damaged disposition"): where the
    // returned goods go. Resellable (default) = back to sellable stock as before;
    // Damaged / Quarantined = into that bucket, never sellable. WrittenOff is not
    // accepted at return time (write-off is a separate approved disposition).
    public SaleReturnDisposition Disposition { get; set; } = SaleReturnDisposition.Resellable;
}

public class ProcessReturn_Command : IRequest<Result<ProcessReturn_Response>>
{
    public Guid OriginalSaleId { get; set; }
    public List<ReturnItemInput> Items { get; set; } = new();
    public string ReturnReason { get; set; } = string.Empty;
    public string? Notes { get; set; }

    /// <summary>
    /// C4 P0-5: required only when a cashier's server-computed refund total exceeds
    /// ShopConfiguration.CashierReturnApprovalLimit. Issued by
    /// POST /api/approval/return-limit-token for this exact sale, lines and total.
    /// </summary>
    public Guid? ReturnApprovalTokenId { get; set; }

    // W4 slice 7 (NR-10, NR-14): optional. The cross-shop delivery this return belongs to, and the shop or godown
    // where the goods go back (default: the delivery's supplying place, else the shop of the return).
    public Guid? DeliveryTaskId { get; set; }
    public StockLocationKind? ReturnLocationKind { get; set; }
    public Guid? ReturnLocationId { get; set; }

    /// <summary>
    /// W2 slice 2b (GAP-W2-003): idempotency key, from the Idempotency-Key header only (same
    /// convention as sales and exchanges). Same key + same request replays the stored result
    /// instead of posting a second return; same key + different request is refused.
    /// Required on the HTTP path (validator); the handler treats a missing key as "no replay".
    /// </summary>
    public string? OperationKey { get; set; }
}

public static class ReturnErrorCodes
{
    public const string ApprovalRequired = "return_approval_required";
    public const string ApprovalInvalid  = "return_approval_invalid";
}

// -- Response shape ---------------------------------------------------------

public class ProcessReturn_ItemResponse
{
    public Guid SaleReturnItemId { get; set; }
    public Guid ProductVariantId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public decimal ReturnQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal { get; set; }
}

public class ProcessReturn_Response
{
    public Guid SaleReturnId { get; set; }
    public Guid OriginalSaleId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime ReturnDate { get; set; }
    public ReturnStatus Status { get; set; }
    public decimal TotalRefundableAmount { get; set; }
    /// <summary>W5.1-0c (F-47): the part of the return value that lowered the customer's dues on the bill.</summary>
    public decimal DuesLowered { get; set; }
    /// <summary>W5.1-0c (F-47): the money that can be paid back (return value less dues lowered).</summary>
    public decimal MoneyRefundable { get; set; }
    public string ReturnReason { get; set; } = string.Empty;
    public List<ProcessReturn_ItemResponse> Items { get; set; } = new();

    /// <summary>W2 slice 2b: true when this response was replayed from a stored idempotency-key result.</summary>
    public bool IsReplay { get; set; }
}

// -- Validator --------------------------------------------------------------

public class ProcessReturn_Validator : AbstractValidator<ProcessReturn_Command>
{
    public ProcessReturn_Validator()
    {
        RuleFor(x => x.OriginalSaleId).NotEmpty().WithMessage("Original sale ID is required.");
        RuleFor(x => x.ReturnReason).NotEmpty().MaximumLength(500).WithMessage("Return reason is required.");
        RuleFor(x => x.Notes).MaximumLength(1000).When(x => x.Notes != null);
        RuleFor(x => x.Items).NotEmpty().WithMessage("At least one item is required for a return.");
        RuleFor(x => x.Items.Count).LessThanOrEqualTo(500).WithMessage("Too many return lines in one request.");
        RuleForEach(x => x.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.SaleItemId).NotEmpty();
            item.RuleFor(i => i.ReturnQuantity).GreaterThan(0).WithMessage("Return quantity must be greater than zero.");
        });

        // W2 slice 2b (GAP-W2-003): a return is a financial posting, so like a sale it needs a key.
        RuleFor(x => x.OperationKey)
            .NotEmpty().WithMessage("Idempotency-Key is required for financial posting.")
            .Length(8, 64).WithMessage("Idempotency-Key must be 8 to 64 characters.")
            .Matches("^[A-Za-z0-9_-]+$").WithMessage("Idempotency-Key may contain only letters, digits, hyphen and underscore.");
    }
}

// -- Handler ----------------------------------------------------------------

public class ProcessReturn_Handler : IRequestHandler<ProcessReturn_Command, Result<ProcessReturn_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext _currentUserContext;

    public ProcessReturn_Handler(
        IAppDbContext context,
        ITenantContext tenantContext,
        ICurrentUserContext currentUserContext)
    {
        _context = context;
        _tenantContext = tenantContext;
        _currentUserContext = currentUserContext;
    }

    public async Task<Result<ProcessReturn_Response>> Handle(
        ProcessReturn_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;
        var userId   = _currentUserContext.UserId;

        // C4 final run (D.4): one disposition per sale line.
        if (request.Items.Any(i => i.Disposition != SaleReturnDisposition.Resellable
                                && i.Disposition != SaleReturnDisposition.Damaged
                                && i.Disposition != SaleReturnDisposition.Quarantined))
            return Result<ProcessReturn_Response>.Failure(
                "Returned goods can go back to sellable stock, damaged or quarantined only.");
        if (request.Items.GroupBy(i => i.SaleItemId).Any(g => g.Select(x => x.Disposition).Distinct().Count() > 1))
            return Result<ProcessReturn_Response>.Failure(
                "A sale line can only have one disposition in a return. Return the damaged units separately.");
        var dispositions = request.Items
            .GroupBy(i => i.SaleItemId)
            .ToDictionary(g => g.Key, g => g.First().Disposition);

        // C4 Phase B - explicit transaction required so the FOR UPDATE row lock
        // taken in step 1b is held across the eligibility read (step 2), the
        // SaleReturnItem inserts (step 6) and the reservation inserts (step 6b),
        // until CommitAsync. Matches CompleteSale_Handler's transaction shape:
        // join an existing transaction if one is already open (e.g. tests).
        await using var transaction = _context.Database.CurrentTransaction is null
            ? await _context.Database.BeginTransactionAsync(cancellationToken)
            : null;

        // 0. W2 slice 2b (GAP-W2-003): idempotency claim, same pattern as CompleteSale and
        //    ProcessExchange. The claim row is inserted in this transaction: a concurrent retry
        //    with the same key waits on it, then replays the committed result; if this posting
        //    fails, the claim rolls back with it and the key can be used again.
        var operationKey = string.IsNullOrWhiteSpace(request.OperationKey) ? null : request.OperationKey.Trim();
        var fingerprint = operationKey is null ? string.Empty : ComputeFingerprint(request);
        if (operationKey is not null)
        {
            var claimed = await _context.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO posted_operations (""Id"", ""CreatedAt"", ""TenantId"", ""OperationKey"", ""OperationType"", ""RequestFingerprint"", ""ResponseJson"")
                VALUES ({Guid.NewGuid()}, {DateTime.UtcNow}, {tenantId}, {operationKey}, {OperationTypeName}, {fingerprint}, {string.Empty})
                ON CONFLICT (""TenantId"", ""OperationKey"") DO NOTHING", cancellationToken);

            if (claimed == 0)
            {
                var existing = await _context.PostedOperations
                    .AsNoTracking()
                    .Where(o => o.TenantId == tenantId && o.OperationKey == operationKey)
                    .Select(o => new { o.OperationType, o.RequestFingerprint, o.ResponseJson })
                    .FirstAsync(cancellationToken);

                if (existing.OperationType != OperationTypeName || existing.RequestFingerprint != fingerprint)
                    return Result<ProcessReturn_Response>.Failure(
                        "This Idempotency-Key was already used with a different request.", "operation_key_conflict");

                if (string.IsNullOrEmpty(existing.ResponseJson))
                    throw new InvalidOperationException("Stored response for this operation key is empty.");

                var replay = JsonSerializer.Deserialize<ProcessReturn_Response>(existing.ResponseJson)
                    ?? throw new InvalidOperationException("Stored response for this operation key could not be read.");
                replay.IsReplay = true;
                return Result<ProcessReturn_Response>.Success(replay);
            }
        }

        // 1. Load the original sale with its invoice and items (tenant-scoped)
        var sale = await _context.Sales
            .Include(s => s.Items)
                .ThenInclude(i => i.ProductVariant)
                    .ThenInclude(v => v.Product)
            .Include(s => s.Invoice)
            .FirstOrDefaultAsync(s => s.Id == request.OriginalSaleId
                                   && s.TenantId == tenantId,
                                 cancellationToken);

        if (sale is null)
            return Result<ProcessReturn_Response>.Failure("Sale not found or does not belong to this store.");

        // W2 slice 2a (GAP-W1-021): with shops, a return is taken in the processing user's open
        // shift, needs Refund in that shop, and a bill that has a shop can only be returned there.
        // Returns never needed a shift before shops were used; that is unchanged (isCash: false).
        var (postingScope, scopeError, scopeErrorCode) = await ShiftGuard.ResolveScopeForPostingAsync(
            _context, tenantId, userId, _currentUserContext.Role, isCash: false,
            new[] { ShopCapability.Refund }, documentShopId: sale.ShopId,
            cancellationToken);
        if (scopeError is not null)
            return Result<ProcessReturn_Response>.Failure(scopeError, scopeErrorCode!);

        // 1b. C4 Phase B - PRIMARY double-refund defense (ADR 002 section 5.5).
        // Lock the original SaleItem rows for the duration of this transaction so
        // concurrent return attempts on the same line serialize: the second waits
        // on the row lock, then re-reads alreadyReturned including the first's
        // committed line at step 2 and correctly fails validation at step 4.
        // This is DISTINCT from the partial unique index on RefundReservation,
        // which is a secondary defense that only blocks two *active* reservations
        // for the same SaleReturnItemId (two returns produce two distinct ids,
        // so the index never fires on the top-level race).
        // W2 slice 2b (GAP-W2-003): locks are taken in a fixed order (by sale line Id), so two
        // multi-line returns or exchanges on the same bill wait for each other instead of
        // deadlocking. (Before W2 the order followed the request and a deadlock was possible.)
        var lockedSaleItemIds = request.Items.Select(i => i.SaleItemId).Distinct().OrderBy(id => id).ToList();
        // Resolve the physical table name from the EF model rather than hardcoding
        // "SaleItems". The project's snake_case naming convention maps SaleItem
        // to sale_items, and a hardcoded name would silently break on any future
        // schema rename.
        var saleItemsTable = _context.Model
            .FindEntityType(typeof(BoutiquePOS.Domain.Entities.Billing.SaleItem))!
            .GetTableName()!;
        // C4 Phase B - PRIMARY double-refund defense (ADR 002 section 5.5).
        // Table name is concatenated from EF model metadata (not user input);
        // {0}/{1} are value parameters for lockedSaleItemIds and tenantId.
        // IgnoreQueryFilters() prevents EF from wrapping the FOR UPDATE in a
        // subquery, which Postgres rejects; tenancy is enforced by TenantId.
        await _context.SaleItems
            .FromSqlRaw(
                "SELECT * FROM \"" + saleItemsTable + "\" WHERE \"Id\" = ANY({0}) AND \"TenantId\" = {1} ORDER BY \"Id\" FOR UPDATE",
                lockedSaleItemIds, tenantId)
            .IgnoreQueryFilters()
            .ToListAsync(cancellationToken);

        // 2-4. C4 P0-1 / P0-2: eligibility and amounts from the shared quote builder.
        //   - Request rows are consolidated by SaleItemId; eligibility is validated on
        //     the TOTAL requested per original sale line (two rows for one line cannot
        //     together exceed the sold quantity).
        //   - Prior returns are read AFTER the FOR UPDATE lock above, so a concurrent
        //     committed return on the same line is included (concurrency defense kept).
        //   - Refund = allocation of the ORIGINAL POSTED line (discounts + invoice
        //     discount share + inclusive/exclusive GST already applied at sale time),
        //     cumulative-target rounding, final units take the exact residual.
        var quoteResult = await ReturnQuoteBuilder.BuildAsync(
            _context, tenantId, sale, request.Items, cancellationToken);
        if (!quoteResult.IsSuccess)
            return Result<ProcessReturn_Response>.Failure(quoteResult.Error!);

        var quote = quoteResult.Data!;
        var totalRefundable = quote.TotalRefundable;

        // 4a. W4 slice 7: goods on a pending cross-shop delivery cannot be returned; a return may belong to a
        //     delivered delivery and may put the goods back at a chosen place of the same legal entity.
        var (deliveryReturn, deliveryError, deliveryCode) = await BoutiquePOS.Application.Features.Deliveries.DeliveryReturnRules.CheckAsync(
            _context, tenantId, _currentUserContext, sale.Id, sale.ShopId,
            quote.Lines.Select(l => (l.SaleItemId, l.ReturnQuantity)).ToList(),
            request.ReturnLocationKind, request.ReturnLocationId, request.DeliveryTaskId, cancellationToken);
        if (deliveryError is not null)
            return Result<ProcessReturn_Response>.Failure(deliveryError, deliveryCode!);

        // 4b. C4 P0-5: server-enforced cashier return limit (approved policy:
        //     cashier <= ShopConfiguration.CashierReturnApprovalLimit, default 1000.00;
        //     above it a 60-second single-use manager token bound to this exact sale,
        //     line set, quantities and server-computed total). Managers/owners are not
        //     limited. The client cannot raise the limit or alter the hashed payload.
        ApprovalToken? approvalToken = null;
        if (RoleNames.IsCashierOnly(_currentUserContext.Role))
        {
            var config = await _context.ShopConfigurations
                .FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken)
                ?? new ShopConfiguration();

            if (totalRefundable > config.CashierReturnApprovalLimit)
            {
                if (request.ReturnApprovalTokenId is null)
                    return Result<ProcessReturn_Response>.Failure(
                        $"Refund total {totalRefundable:F2} exceeds the cashier return limit of " +
                        $"{config.CashierReturnApprovalLimit:F2}. Manager approval is required.",
                        ReturnErrorCodes.ApprovalRequired);

                approvalToken = await _context.ApprovalTokens
                    .FirstOrDefaultAsync(t => t.Id == request.ReturnApprovalTokenId
                                           && t.TenantId == tenantId,
                                         cancellationToken);

                var tokenError = ValidateReturnLimitToken(
                    approvalToken, userId, request.OriginalSaleId, quote);
                if (tokenError is not null)
                    return Result<ProcessReturn_Response>.Failure(tokenError, ReturnErrorCodes.ApprovalInvalid);
            }
        }

        // 5-9b. Posting core: SaleReturn header, token consumption, SaleReturnItems +
        // RefundReservations, inventory reversal, ledgers. Extracted to
        // ReturnPostingService (C4 ADR 007 Step 3a) so ProcessExchange's return leg
        // can reuse it; no behaviour change here.
        var postResult = await ReturnPostingService.PostAsync(
            _context,
            new ReturnPostingService.Input(
                TenantId: tenantId,
                UserId: userId,
                OriginalSaleId: request.OriginalSaleId,
                OriginalInvoiceNumber: sale.Invoice?.InvoiceNumber,
                ReturnReason: request.ReturnReason,
                Notes: request.Notes,
                Quote: quote,
                ApprovalToken: approvalToken,
                Dispositions: dispositions,
                ShopId: postingScope!.ShopId,
                CounterId: postingScope.CounterId,
                ReturnPlace: deliveryReturn!.Place,
                DeliveryTaskId: deliveryReturn.DeliveryTaskId),
            cancellationToken);

        if (!postResult.IsSuccess)
            return postResult.Code is not null
                ? Result<ProcessReturn_Response>.Failure(postResult.Error!, postResult.Code)
                : Result<ProcessReturn_Response>.Failure(postResult.Error!);

        var saleReturn = postResult.Data!.SaleReturn;
        var returnItemResponses = postResult.Data!.ItemResponses;

        var response = new ProcessReturn_Response
        {
            SaleReturnId          = saleReturn.Id,
            OriginalSaleId        = request.OriginalSaleId,
            InvoiceNumber         = sale.Invoice?.InvoiceNumber ?? string.Empty,
            ReturnDate            = saleReturn.ReturnDate,
            Status                = saleReturn.Status,
            TotalRefundableAmount = totalRefundable,
            DuesLowered           = postResult.Data!.DuesLowered,
            MoneyRefundable       = postResult.Data!.MoneyRefundable,
            ReturnReason          = saleReturn.ReturnReason,
            Items                 = returnItemResponses
        };

        // 9c. W2 slice 2b: store the replayable response in the claimed row, in the same
        //     transaction as the return, so a committed return always has a response to replay.
        if (operationKey is not null)
        {
            var stored = await _context.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE posted_operations
                SET ""ResponseJson"" = {JsonSerializer.Serialize(response)}, ""UpdatedAt"" = {DateTime.UtcNow}
                WHERE ""TenantId"" = {tenantId} AND ""OperationKey"" = {operationKey}", cancellationToken);
            if (stored != 1)
                throw new InvalidOperationException("Operation key row was not found when storing the response.");
        }

        // 10. Save inside the explicit transaction, then commit. The FOR UPDATE
        // lock taken at 1b is held until CommitAsync; if any step above throws,
        // the await using disposes without commit and Postgres rolls back.
        await _context.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
            await transaction.CommitAsync(cancellationToken);

        return Result<ProcessReturn_Response>.Success(response);
    }

    private const string OperationTypeName = "ProcessReturn";

    /// <summary>
    /// W2 slice 2b: what a replay must match - sale, lines (sorted), dispositions, reason,
    /// notes and approval token. Culture-invariant.
    /// </summary>
    private static string ComputeFingerprint(ProcessReturn_Command r)
    {
        static string Q(string? s) => s is null ? "null" : JsonSerializer.Serialize(s.Trim());
        var sb = new StringBuilder();
        sb.Append("sale=").Append(r.OriginalSaleId.ToString("D")).Append('|');
        foreach (var i in r.Items.OrderBy(i => i.SaleItemId).ThenBy(i => i.ReturnQuantity).ThenBy(i => (int)i.Disposition))
            sb.Append("line=").Append(i.SaleItemId.ToString("D")).Append(',')
              .Append(i.ReturnQuantity.ToString("0.############################", CultureInfo.InvariantCulture)).Append(',')
              .Append((int)i.Disposition).Append('|');
        sb.Append("reason=").Append(Q(r.ReturnReason)).Append('|');
        sb.Append("notes=").Append(Q(r.Notes)).Append('|');
        sb.Append("token=").Append(r.ReturnApprovalTokenId?.ToString("D") ?? "null");
        // W4 slice 7: only when used, so a replay of an older request still matches.
        if (r.DeliveryTaskId is not null || r.ReturnLocationId is not null)
            sb.Append("|delivery=").Append(r.DeliveryTaskId?.ToString("D") ?? "null")
              .Append("|place=").Append(r.ReturnLocationKind?.ToString() ?? "null").Append(':').Append(r.ReturnLocationId?.ToString("D") ?? "null");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    /// <summary>
    /// C4 P0-5 token checks. Returns null when valid, otherwise a cashier-readable
    /// reason. Consumption itself is done atomically by the caller.
    /// </summary>
    private static string? ValidateReturnLimitToken(
        ApprovalToken? token,
        Guid cashierUserId,
        Guid originalSaleId,
        ReturnQuoteBuilder.Quote quote)
    {
        if (token is null)
            return "Manager approval not found.";
        if (token.Purpose != ApprovalPurpose.ReturnLimitException)
            return "This approval is not a return-limit approval.";
        if (token.ConsumedAt is not null)
            return "Manager approval has already been used.";
        if (token.ExpiresAt <= DateTime.UtcNow)
            return "Manager approval has expired. Please ask the manager to approve again.";
        if (token.CashierUserId != cashierUserId)
            return "This approval was issued for a different cashier.";

        var expected = ApprovalPayloadHasher.ComputeReturnLimitHash(
            originalSaleId,
            quote.Lines.Select(l => (l.SaleItemId, l.ReturnQuantity)),
            quote.TotalRefundable);
        if (!string.Equals(expected, token.ApprovedPayloadHash, StringComparison.OrdinalIgnoreCase))
            return "This approval does not match the current return (items, quantities or amount changed).";

        return null;
    }
}
