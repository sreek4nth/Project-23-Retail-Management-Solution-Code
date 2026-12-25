using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Common.Shifts;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Features.Returns.Common;
using BoutiquePOS.Application.Features.Returns.ProcessReturn;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BoutiquePOS.Application.Features.Returns.ProcessExchange;

// -- Input shape ------------------------------------------------------------

public class ProcessExchange_Command : IRequest<Result<ProcessExchange_Response>>
{
    public Guid OriginalSaleId { get; set; }

    /// <summary>Items from the original sale being returned as part of this exchange.</summary>
    public List<ReturnItemInput> ReturnItems { get; set; } = new();

    /// <summary>The replacement product variant the customer is receiving.</summary>
    public Guid ReplacementProductVariantId { get; set; }
    public decimal ReplacementQuantity { get; set; }

    public string ReturnReason { get; set; } = string.Empty;
    public string? Notes { get; set; }

    /// <summary>
    /// C4 ADR 007 Step 3b: the return leg gets exactly ProcessReturn's cashier
    /// return-limit treatment. Required only when the server-computed return
    /// value exceeds ShopConfiguration.CashierReturnApprovalLimit for a
    /// cashier-only user. Issued by POST /api/approval/return-limit-token for
    /// this exact sale, lines and total (same endpoint ProcessReturn uses).
    /// </summary>
    public Guid? ReturnApprovalTokenId { get; set; }

    /// <summary>
    /// ADR 007 Section 5.3: tenders for (replacement grand total - exchange
    /// credit applied) when the replacement sale is worth more than the
    /// return. Must be empty when the return value covers the replacement in
    /// full (Section 5.2 / 5.5).
    /// </summary>
    public List<CompleteSalePaymentInput> Payments { get; set; } = new();

    /// <summary>
    /// ADR 007 Section 5.2: how the leftover (return value - replacement
    /// grand total) is refunded when the return is worth more than the
    /// replacement. Required only in that case; must be Cash, UPI, or
    /// StoreCredit (same restriction as SettleRefund).
    /// </summary>
    public PaymentMode? LeftoverRefundMode { get; set; }

    /// <summary>Required only when LeftoverRefundMode is UPI.</summary>
    public string? LeftoverReferenceNumber { get; set; }

    /// <summary>
    /// Optional client idempotency key for this financial posting, mirroring
    /// CompleteSale_Command.OperationKey. Same key + same request replays the
    /// stored response; same key + a different request is a conflict. Optional
    /// for now (not yet required) so existing callers are unaffected until the
    /// frontend sends it.
    /// </summary>
    public string? OperationKey { get; set; }
}

// -- Response shape ---------------------------------------------------------

public class ProcessExchange_Response
{
    public Guid SaleReturnId { get; set; }
    public Guid ExchangeTransactionId { get; set; }
    public Guid OriginalSaleId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime ReturnDate { get; set; }
    public ReturnStatus Status { get; set; }

    /// <summary>R - the return leg's total refundable value.</summary>
    public decimal ReturnValue { get; set; }
    public List<ProcessReturn_ItemResponse> ReturnedItems { get; set; } = new();

    public Guid ReplacementSaleId { get; set; }
    public string ReplacementInvoiceNumber { get; set; } = string.Empty;
    /// <summary>G - the replacement sale's grand total, GST included.</summary>
    public decimal ReplacementSaleGrandTotal { get; set; }
    public string ReplacementSku { get; set; } = string.Empty;
    public string ReplacementProductName { get; set; } = string.Empty;
    public decimal ReplacementQuantity { get; set; }
    public decimal ReplacementUnitPrice { get; set; }
    public decimal ReplacementGstAmount { get; set; }

    /// <summary>min(R, G) - the value applied from the return onto the replacement sale.</summary>
    public decimal ExchangeCreditApplied { get; set; }
    /// <summary>Extra tenders collected beyond the exchange credit, when G &gt; R. Zero otherwise.</summary>
    public decimal AmountCustomerPaid { get; set; }
    /// <summary>Leftover refunded back to the customer, when R &gt; G. Zero otherwise.</summary>
    public decimal AmountRefundedToCustomer { get; set; }
    public PaymentMode? LeftoverRefundMode { get; set; }
    /// <summary>W5.1-0c (F-47): the part of the returned goods' value that lowered the customer's dues on the bill.</summary>
    public decimal DuesLowered { get; set; }

    /// <summary>True when this response was replayed from a stored idempotency-key result, not freshly posted.</summary>
    public bool IsReplay { get; set; }
}

// -- Validator --------------------------------------------------------------

public class ProcessExchange_Validator : AbstractValidator<ProcessExchange_Command>
{
    public ProcessExchange_Validator()
    {
        RuleFor(x => x.OriginalSaleId).NotEmpty();
        RuleFor(x => x.ReturnItems).NotEmpty().WithMessage("At least one item must be returned in an exchange.");
        // C4 final run (D.4): an exchange's returned goods go back to sellable stock;
        // a damaged item is returned through Process Return instead.
        RuleFor(x => x.ReturnItems)
            .Must(items => items.All(i => i.Disposition == SaleReturnDisposition.Resellable))
            .WithMessage("Exchanged items go back to sellable stock. Return a damaged item through Process Return.");
        RuleForEach(x => x.ReturnItems).ChildRules(item =>
        {
            item.RuleFor(i => i.SaleItemId).NotEmpty();
            item.RuleFor(i => i.ReturnQuantity).GreaterThan(0);
        });
        RuleFor(x => x.ReplacementProductVariantId).NotEmpty().WithMessage("Replacement product variant is required.");
        RuleFor(x => x.ReplacementQuantity).GreaterThan(0).WithMessage("Replacement quantity must be greater than zero.");
        RuleFor(x => x.ReturnReason).NotEmpty().MaximumLength(500);
        RuleFor(x => x.Notes).MaximumLength(1000).When(x => x.Notes != null);

        RuleForEach(x => x.Payments).ChildRules(p =>
        {
            p.RuleFor(x => x.Amount).GreaterThan(0).WithMessage("Each payment must be a positive amount.");
        });

        // ADR 007 5.2 - same mode restriction as SettleRefund_Validator.
        RuleFor(x => x.LeftoverRefundMode)
            .Must(m => !m.HasValue || m == PaymentMode.Cash || m == PaymentMode.UPI || m == PaymentMode.StoreCredit)
            .WithMessage("Leftover refund mode must be Cash, UPI, or StoreCredit.");
        RuleFor(x => x.LeftoverReferenceNumber)
            .NotEmpty().WithMessage("Reference number is required for a UPI leftover refund.")
            .When(x => x.LeftoverRefundMode == PaymentMode.UPI);
        RuleFor(x => x.LeftoverReferenceNumber)
            .MaximumLength(200).When(x => x.LeftoverReferenceNumber != null);

        // Optional idempotency key (see ProcessExchange_Command.OperationKey).
        RuleFor(x => x.OperationKey)
            .Length(8, 64).WithMessage("Idempotency-Key must be 8 to 64 characters.")
            .Matches("^[A-Za-z0-9_-]+$").WithMessage("Idempotency-Key may contain only letters, digits, hyphen and underscore.")
            .When(x => !string.IsNullOrWhiteSpace(x.OperationKey));
    }
}

// -- Handler ----------------------------------------------------------------

public class ProcessExchange_Handler : IRequestHandler<ProcessExchange_Command, Result<ProcessExchange_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext _currentUserContext;
    private readonly IInvoiceNumberGenerator _invoiceNumberGenerator;
    private readonly IAuditLogService _auditLog;
    private readonly IStoreCreditService _storeCredit;

    public ProcessExchange_Handler(
        IAppDbContext context,
        ITenantContext tenantContext,
        ICurrentUserContext currentUserContext,
        IInvoiceNumberGenerator invoiceNumberGenerator,
        IAuditLogService auditLog,
        IStoreCreditService storeCredit)
    {
        _context = context;
        _tenantContext = tenantContext;
        _currentUserContext = currentUserContext;
        _invoiceNumberGenerator = invoiceNumberGenerator;
        _auditLog = auditLog;
        _storeCredit = storeCredit;
    }

    public async Task<Result<ProcessExchange_Response>> Handle(
        ProcessExchange_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;
        var userId   = _currentUserContext.UserId;

        // C4 ADR 007: explicit transaction so the FOR UPDATE lock on the original
        // sale lines is held until commit, and the return leg, the settlement of
        // every refund reservation, and the replacement sale all commit together
        // or not at all - same shape as ProcessReturn_Handler / CompleteSale_Handler.
        await using var transaction = _context.Database.CurrentTransaction is null
            ? await _context.Database.BeginTransactionAsync(cancellationToken)
            : null;

        // 0. Idempotency claim (mirrors CompleteSale_Handler). Optional today -
        //    only engaged when the caller sends OperationKey/Idempotency-Key.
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
                    .Select(o => new { o.RequestFingerprint, o.ResponseJson })
                    .FirstAsync(cancellationToken);

                if (existing.RequestFingerprint != fingerprint)
                    return Result<ProcessExchange_Response>.Failure(
                        "This Idempotency-Key was already used with a different request.", "operation_key_conflict");

                if (string.IsNullOrEmpty(existing.ResponseJson))
                    throw new InvalidOperationException("Stored response for this operation key is empty.");

                var replay = JsonSerializer.Deserialize<ProcessExchange_Response>(existing.ResponseJson)
                    ?? throw new InvalidOperationException("Stored response for this operation key could not be read.");
                replay.IsReplay = true;
                return Result<ProcessExchange_Response>.Success(replay);
            }
        }

        // 1. Load original sale
        var sale = await _context.Sales
            .Include(s => s.Items)
                .ThenInclude(i => i.ProductVariant)
                    .ThenInclude(v => v.Product)
            .Include(s => s.Invoice)
            .FirstOrDefaultAsync(s => s.Id == request.OriginalSaleId
                                   && s.TenantId == tenantId,
                                 cancellationToken);

        if (sale is null)
            return Result<ProcessExchange_Response>.Failure("Sale not found or does not belong to this store.");

        // 2. Load replacement variant with stock
        var replacementVariant = await _context.ProductVariants
            .Include(v => v.Product)
            .Include(v => v.InventoryStock)
            .FirstOrDefaultAsync(v => v.Id == request.ReplacementProductVariantId
                                   && v.TenantId == tenantId
                                   && v.IsActive,
                                 cancellationToken);

        if (replacementVariant is null)
            return Result<ProcessExchange_Response>.Failure("Replacement product variant not found or is inactive.");

        // 3. Validate replacement stock availability (early, user-friendly check -
        //    SalePostingService re-checks atomically via a conditional UPDATE below).
        var replacementAvailable = replacementVariant.InventoryStock?.QuantityOnHand ?? 0;
        if (replacementAvailable < request.ReplacementQuantity)
            return Result<ProcessExchange_Response>.Failure(
                $"Insufficient stock for replacement item {replacementVariant.Sku}. " +
                $"Available: {replacementAvailable}, requested: {request.ReplacementQuantity}.");

        // 4. C4 P0-1/P0-2 (the exchange's returned side): lock the original sale
        //    lines, then price and validate through the shared quote builder -
        //    identical to ProcessReturn_Handler's steps 1b-4.
        //    W2 slice 2b (GAP-W2-003): fixed lock order (by sale line Id), same as ProcessReturn.
        var lockedSaleItemIds = request.ReturnItems.Select(i => i.SaleItemId).Distinct().OrderBy(id => id).ToList();
        var saleItemsTable = _context.Model
            .FindEntityType(typeof(BoutiquePOS.Domain.Entities.Billing.SaleItem))!
            .GetTableName()!;
        await _context.SaleItems
            .FromSqlRaw(
                "SELECT * FROM \"" + saleItemsTable + "\" WHERE \"Id\" = ANY({0}) AND \"TenantId\" = {1} ORDER BY \"Id\" FOR UPDATE",
                lockedSaleItemIds, tenantId)
            .IgnoreQueryFilters()
            .ToListAsync(cancellationToken);

        var quoteResult = await ReturnQuoteBuilder.BuildAsync(
            _context, tenantId, sale, request.ReturnItems, cancellationToken);
        if (!quoteResult.IsSuccess)
            return Result<ProcessExchange_Response>.Failure(quoteResult.Error!);

        var quote = quoteResult.Data!;
        var returnValue = quote.TotalRefundable; // R

        // W4 slice 7: goods still waiting on a pending cross-shop delivery cannot be exchanged either.
        var (_, deliveryError, deliveryCode) = await BoutiquePOS.Application.Features.Deliveries.DeliveryReturnRules.CheckAsync(
            _context, tenantId, _currentUserContext, sale.Id, sale.ShopId,
            quote.Lines.Select(l => (l.SaleItemId, l.ReturnQuantity)).ToList(), null, null, null, cancellationToken);
        if (deliveryError is not null)
            return Result<ProcessExchange_Response>.Failure(deliveryError, deliveryCode!);

        // 5. C4 P0-5 (exactly ProcessReturn_Handler's cashier return-limit check,
        //    applied to the exchange's return leg). Managers/owners are not limited.
        ApprovalToken? returnApprovalToken = null;
        if (RoleNames.IsCashierOnly(_currentUserContext.Role))
        {
            var config = await _context.ShopConfigurations
                .FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken)
                ?? new ShopConfiguration();

            if (returnValue > config.CashierReturnApprovalLimit)
            {
                if (request.ReturnApprovalTokenId is null)
                    return Result<ProcessExchange_Response>.Failure(
                        $"Refund total {returnValue:F2} exceeds the cashier return limit of " +
                        $"{config.CashierReturnApprovalLimit:F2}. Manager approval is required.",
                        ReturnErrorCodes.ApprovalRequired);

                returnApprovalToken = await _context.ApprovalTokens
                    .FirstOrDefaultAsync(t => t.Id == request.ReturnApprovalTokenId
                                           && t.TenantId == tenantId,
                                         cancellationToken);

                var tokenError = ValidateReturnLimitToken(
                    returnApprovalToken, userId, request.OriginalSaleId, quote);
                if (tokenError is not null)
                    return Result<ProcessExchange_Response>.Failure(tokenError, ReturnErrorCodes.ApprovalInvalid);
            }
        }

        // 6. Price the replacement sale leg exactly like CompleteSale: GST,
        //    tax-inclusive/exclusive, everything SaleCalculator already knows how
        //    to do. No discount/override fields on the replacement line yet - ADR
        //    007 doesn't call for them, and adding them is out of scope here.
        var calcLines = new List<SaleCalculator.SaleLineCalcInput>
        {
            new(replacementVariant.Id, request.ReplacementQuantity, replacementVariant.SellingPrice,
                replacementVariant.Product.GstRate, replacementVariant.Product.IsTaxInclusive, null, null)
        };
        var calc = SaleCalculator.CalculateSale(calcLines, null, null);
        var replacementGrandTotal = calc.GrandTotal; // G

        // 7. ADR 007 Section 5.1/5.2 (C4 A03, owner-approved 2026-12-04):
        //    ExchangeCreditApplied = min(R, G) exactly. Physical ReturnQuantity
        //    is never split any more (see the settlement loop, step 12, and the
        //    ADR 002 addendum), so there is no whole-unit shortfall: creditBudget
        //    is always fully achievable. customerOwes and leftoverOwed are exact
        //    and mutually exclusive - exactly one of them can be positive.
        //
        //    W5.1-0c (F-47): goods from a bill the customer still owes on first lower those dues; only the
        //    money really received for them (M = R - dues lowered) can pay for the replacement or be paid
        //    back. The bill's due rows are locked here (and again, in the same transaction, when the return
        //    is posted), so the amount cannot change in between.
        var owedOnBill = await CreditReturnRule.OutstandingAsync(_context, tenantId, request.OriginalSaleId, lockRows: true, cancellationToken);
        var duesLowered = Math.Min(returnValue, owedOnBill.Amount);
        var moneyValue = returnValue - duesLowered; // M
        var creditBudget = Math.Min(moneyValue, replacementGrandTotal);
        var customerOwes = Math.Max(0m, replacementGrandTotal - creditBudget); // > 0 only when G > M
        var leftoverOwed = Math.Max(0m, moneyValue - creditBudget);          // > 0 only when M > G

        // 8. Validate the extra tenders (5.3) / leftover refund mode (5.2)
        //    against whichever single branch applies - customerOwes and
        //    leftoverOwed can never both be positive (see step 7).
        var extraTenders = request.Payments
            .Select(p => new PaymentValidator.PaymentSplitInput(
                p.PaymentMode, p.Amount, p.ReferenceNumber,
                p.CashReceived, p.CashApplied, p.ChangeGiven, p.Operator))
            .ToList();

        if (customerOwes > 0m)
        {
            if (extraTenders.Count == 0)
                return Result<ProcessExchange_Response>.Failure(
                    $"The replacement is worth {customerOwes:F2} more than the exchange credit covers. " +
                    (duesLowered > 0m ? $"{duesLowered:F2} of the returned goods lowered the dues still owed on the bill. " : "") +
                    "At least one payment is required for the difference.");

            var reconError = PaymentValidator.GetReconciliationError(customerOwes, extraTenders);
            if (reconError is not null)
                return Result<ProcessExchange_Response>.Failure(reconError);

            if (request.LeftoverRefundMode.HasValue)
                return Result<ProcessExchange_Response>.Failure(
                    "No leftover refund applies when the replacement value is greater than or equal to the return value.");
        }
        else
        {
            if (extraTenders.Count > 0)
                return Result<ProcessExchange_Response>.Failure(
                    "No additional payment is needed; the exchange credit covers the replacement in full.");
        }

        if (leftoverOwed > 0m)
        {
            if (!request.LeftoverRefundMode.HasValue)
                return Result<ProcessExchange_Response>.Failure(
                    "This exchange leaves a store-credit balance owed back to the customer. Choose how to refund " +
                    "the remaining amount (Cash, UPI, or Store Credit).");

            if (request.LeftoverRefundMode == PaymentMode.StoreCredit && !sale.CustomerId.HasValue)
                return Result<ProcessExchange_Response>.Failure(
                    "Store-credit refund requires an identified customer on the original sale. Walk-in sales cannot receive store credit.");
        }

        // 9. C4 P0-6: cash must be taken/paid out against the cashier's open shift.
        //    Covers both legs - an extra cash tender on the sale side and a cash
        //    leftover refund on the return side both draw from the same drawer.
        var isCash = extraTenders.Any(t => t.PaymentMode == PaymentMode.Cash)
                  || request.LeftoverRefundMode == PaymentMode.Cash;
        // W2 slice 2a: with shops, an exchange is a return plus a sale in the shift's shop -
        // Sell and Refund there, and the original bill must belong to that shop.
        var (postingScope, shiftError, shiftErrorCode) = await ShiftGuard.ResolveScopeForPostingAsync(
            _context, tenantId, userId, _currentUserContext.Role, isCash,
            new[] { ShopCapability.Sell, ShopCapability.Refund }, documentShopId: sale.ShopId,
            cancellationToken);
        if (shiftError is not null)
            return Result<ProcessExchange_Response>.Failure(shiftError, shiftErrorCode!);
        var shiftId = postingScope!.ShiftId;

        // 10. creditBudget/customerOwes/leftoverOwed were already computed above
        //     (step 7) and are exact - no further adjustment is needed before
        //     posting.

        // 11. Post the return leg exactly like ProcessReturn (ReturnPostingService,
        //     Step 3a) - same SaleReturn header, token consumption, SaleReturnItem +
        //     RefundReservation per line, inventory reversal, ledgers. The FULL,
        //     UNSPLIT quote is posted here (C4 A03): physical ReturnQuantity is
        //     never divided to make the money work out - only the reservation's
        //     financial allocation is split, in the settlement loop below, when a
        //     single line's value must straddle both credit and leftover refund.
        var returnPostResult = await ReturnPostingService.PostAsync(
            _context,
            new ReturnPostingService.Input(
                TenantId: tenantId,
                UserId: userId,
                OriginalSaleId: request.OriginalSaleId,
                OriginalInvoiceNumber: sale.Invoice?.InvoiceNumber,
                ReturnReason: request.ReturnReason,
                Notes: request.Notes,
                Quote: quote,
                ApprovalToken: returnApprovalToken,
                ShopId: postingScope.ShopId,
                CounterId: postingScope.CounterId),
            cancellationToken);

        if (!returnPostResult.IsSuccess)
            return returnPostResult.Code is not null
                ? Result<ProcessExchange_Response>.Failure(returnPostResult.Error!, returnPostResult.Code)
                : Result<ProcessExchange_Response>.Failure(returnPostResult.Error!);

        var saleReturn          = returnPostResult.Data!.SaleReturn;
        var saleReturnItems     = returnPostResult.Data!.SaleReturnItems; // parallel to quote.Lines, 1:1, never skips a line
        var refundReservations  = returnPostResult.Data!.RefundReservations; // filtered: only lines with lineTotal > 0
        var returnItemResponses = returnPostResult.Data!.ItemResponses;

        // 12. Settle every reservation inline, in this same transaction - credit
        //     lines via ExchangeCredit, leftover lines (R > G only) via the
        //     customer's chosen LeftoverRefundMode. These reservations were just
        //     created above and are not yet saved, so this is a direct property
        //     mutation on tracked entities (no ExecuteUpdateAsync / race defense
        //     needed - SettleRefund_Handler's race defense is for settling an
        //     EXISTING persisted row from a separate request).
        //
        //     C4 A03 (ADR 002 addendum, 2026-12-04): a line whose reservation
        //     straddles the credit/leftover boundary is split by VALUE only,
        //     never by physical ReturnQuantity. The primary reservation (already
        //     created by ReturnPostingService) is shrunk in place to the credit
        //     portion and tagged AllocationKind.ExchangeCredit; a brand-new
        //     companion reservation is created directly in the Settled state
        //     (never Pending/Unknown) for the leftover portion, tagged
        //     AllocationKind.Refund, with ReservedQuantity = 0 (convention: the
        //     primary row keeps the line's full ReservedQuantity, so summing
        //     ReservedQuantity across reservations never double-counts physical
        //     stock). reservationsBySaleReturnItemId is built from
        //     ReturnPostingService's output, which still creates exactly one
        //     reservation per line - the second, split-off reservation only ever
        //     comes from this loop, never from posting, so the lookup below
        //     cannot hit a duplicate key.
        var reservationsBySaleReturnItemId = refundReservations.ToDictionary(r => r.SaleReturnItemId);
        var now = DateTime.UtcNow;
        var actualCreditApplied = 0m;
        var actualLeftoverRefunded = 0m;
        var remainingCreditBudget = creditBudget;

        void SettleAsCredit(RefundReservation res, decimal amount)
        {
            res.State = RefundReservationState.Settled;
            res.ResolvedAt = now;
            res.ResolvedByUserId = userId;
            res.AllocationKind = RefundReservationAllocationKind.ExchangeCredit;

            _context.RefundTransactions.Add(new RefundTransaction
            {
                TenantId = tenantId,
                SaleReturnId = saleReturn.Id,
                RefundReservationId = res.Id,
                ShiftId = shiftId,
                RefundMode = PaymentMode.ExchangeCredit,
                RefundAmount = amount,
                ProcessedByUserId = userId,
                RefundedAt = now,
                // Internal ledger move, not an external payment - confirmed
                // immediately, same reasoning as Cash/StoreCredit in RecordRefund_Handler.
                ConfirmationStatus = RefundConfirmationStatus.Confirmed,
                ConfirmedAt = now,
                ConfirmedByUserId = userId
            });
            actualCreditApplied += amount;
        }

        async Task SettleAsLeftoverAsync(RefundReservation res, decimal amount)
        {
            res.State = RefundReservationState.Settled;
            res.ResolvedAt = now;
            res.ResolvedByUserId = userId;
            res.AllocationKind = RefundReservationAllocationKind.Refund;

            var mode = request.LeftoverRefundMode!.Value;
            var isUpi = mode == PaymentMode.UPI;
            var refundTx = new RefundTransaction
            {
                TenantId = tenantId,
                SaleReturnId = saleReturn.Id,
                RefundReservationId = res.Id,
                ShiftId = shiftId,
                RefundMode = mode,
                RefundAmount = amount,
                ReferenceNumber = request.LeftoverReferenceNumber?.Trim(),
                ProcessedByUserId = userId,
                RefundedAt = now,
                ConfirmationStatus = isUpi ? RefundConfirmationStatus.PendingConfirmation : RefundConfirmationStatus.Confirmed,
                ConfirmedAt = isUpi ? null : now,
                ConfirmedByUserId = isUpi ? null : userId
            };
            _context.RefundTransactions.Add(refundTx);
            actualLeftoverRefunded += amount;

            if (mode == PaymentMode.StoreCredit)
            {
                await _storeCredit.IssueAsync(
                    tenantId, sale.CustomerId!.Value, amount,
                    "RefundTransaction", refundTx.Id, userId, cancellationToken);
            }
        }

        for (var i = 0; i < saleReturnItems.Count; i++)
        {
            var sri = saleReturnItems[i];
            if (!reservationsBySaleReturnItemId.TryGetValue(sri.Id, out var reservation))
                continue; // zero-value line: nothing to settle

            var lineAmount = reservation.ReservedAmount;

            if (remainingCreditBudget <= 0m)
            {
                await SettleAsLeftoverAsync(reservation, lineAmount);
            }
            else if (lineAmount <= remainingCreditBudget)
            {
                SettleAsCredit(reservation, lineAmount);
                remainingCreditBudget -= lineAmount;
            }
            else
            {
                // Straddles: split this ONE reservation's VALUE, never its
                // ReturnQuantity or the underlying SaleReturnItem.
                var creditPortion = remainingCreditBudget;
                var leftoverPortion = lineAmount - creditPortion;

                reservation.ReservedAmount = creditPortion;
                SettleAsCredit(reservation, creditPortion);

                var companion = new RefundReservation
                {
                    TenantId = tenantId,
                    SaleReturnItemId = sri.Id,
                    ReservedQuantity = 0m, // convention: primary row keeps the full ReservedQuantity
                    ReservedAmount = leftoverPortion,
                    ReservedAt = now
                };
                _context.RefundReservations.Add(companion);
                await SettleAsLeftoverAsync(companion, leftoverPortion);

                remainingCreditBudget = 0m;
            }
        }

        // Defensive invariant check (ADR 007 Section 4 / ADR 002 addendum): every
        // rupee of the return either became exchange credit or a leftover refund,
        // and the totals must match the exact budgets computed in step 7.
        if (actualCreditApplied != creditBudget || actualLeftoverRefunded != leftoverOwed)
            throw new InvalidOperationException(
                $"C4 A03 settlement invariant violated: actualCreditApplied={actualCreditApplied} " +
                $"(expected {creditBudget}), actualLeftoverRefunded={actualLeftoverRefunded} (expected {leftoverOwed}).");

        // Every reservation this return can have was just settled above (credit
        // or leftover), so the return is complete as of this transaction.
        saleReturn.Status = ReturnStatus.Completed;
        saleReturn.UpdatedAt = now;

        // 13. Post the replacement sale leg exactly like CompleteSale
        //     (SalePostingService, Step 1): GST, invoice, cost snapshot, stock
        //     decrement, shift attribution. Tendered by the ExchangeCredit split
        //     (linked back to this SaleReturn) plus any extra tenders from G > R.
        Domain.Entities.Customer.Customer? customer = null;
        if (sale.CustomerId.HasValue)
        {
            customer = await _context.Customers
                .FirstOrDefaultAsync(c => c.Id == sale.CustomerId.Value && c.TenantId == tenantId, cancellationToken);
        }

        var salePayments = new List<SalePostingService.PaymentInput>
        {
            new(PaymentMode.ExchangeCredit, actualCreditApplied, ReferenceNumber: null,
                CashReceived: null, CashApplied: null, ChangeGiven: null, Operator: "Exchange",
                ExchangeSaleReturnId: saleReturn.Id)
        };
        salePayments.AddRange(request.Payments.Select(p => new SalePostingService.PaymentInput(
            p.PaymentMode, p.Amount, p.ReferenceNumber, p.CashReceived, p.CashApplied, p.ChangeGiven, p.Operator)));

        var salePostInput = new SalePostingService.Input(
            TenantId: tenantId,
            CashierUserId: userId,
            ShiftId: shiftId,
            CustomerId: sale.CustomerId,
            CustomerReference: null,
            Customer: customer,
            VariantMap: new Dictionary<Guid, Domain.Entities.Catalog.ProductVariant> { [replacementVariant.Id] = replacementVariant },
            Items: new List<SalePostingService.LineInput>
            {
                new(replacementVariant.Id, request.ReplacementQuantity, null, null, null)
            },
            Payments: salePayments,
            InvoiceDiscountType: null,
            InvoiceDiscountValue: null,
            Calc: calc,
            IsCreditSale: false,
            CreditPortion: 0m,
            CreditApprovalTokenId: null,
            ApprovalToken: null,
            ShopId: postingScope.ShopId,
            CounterId: postingScope.CounterId);

        var salePostResult = await SalePostingService.PostAsync(
            _context, _invoiceNumberGenerator, _auditLog, _storeCredit, salePostInput, cancellationToken);
        if (!salePostResult.IsSuccess)
            return salePostResult.Code is { } postCode ? Result<ProcessExchange_Response>.Failure(salePostResult.Error!, postCode) : Result<ProcessExchange_Response>.Failure(salePostResult.Error!);

        var replacementSale = salePostResult.Data!.Sale;
        var replacementInvoiceNumber = salePostResult.Data!.InvoiceNumber;
        var replacementGstAmount = calc.Lines.Sum(l => l.GstAmount);

        // 14. Exchange link row (ADR 007 Section 4 invariant: ExchangeCreditApplied
        //     = SUM(ExchangeCredit refund rows) = ExchangeCredit split amount on
        //     ReplacementSale = min(R, G); both equal actualCreditApplied here).
        var exchangeTx = new ExchangeTransaction
        {
            TenantId = tenantId,
            SaleReturnId = saleReturn.Id,
            ReplacementProductVariantId = replacementVariant.Id,
            ReplacementQuantity = request.ReplacementQuantity,
            ReplacementUnitPrice = replacementVariant.SellingPrice,
            DifferenceAmount = replacementGrandTotal - returnValue,
            ProcessedByUserId = userId,
            ReplacementSaleId = replacementSale.Id,
            ExchangeCreditApplied = actualCreditApplied
        };
        _context.ExchangeTransactions.Add(exchangeTx);

        // 15. Build the response FIRST (mirrors CompleteSale_Handler) - it must
        //     exist as a value before the idempotency row is written, otherwise
        //     there is nothing to persist for a future replay to read back.
        var response = new ProcessExchange_Response
        {
            SaleReturnId             = saleReturn.Id,
            ExchangeTransactionId    = exchangeTx.Id,
            OriginalSaleId           = request.OriginalSaleId,
            InvoiceNumber            = sale.Invoice?.InvoiceNumber ?? string.Empty,
            ReturnDate               = saleReturn.ReturnDate,
            Status                   = saleReturn.Status,
            ReturnValue              = returnValue,
            ReturnedItems            = returnItemResponses,
            ReplacementSaleId        = replacementSale.Id,
            ReplacementInvoiceNumber = replacementInvoiceNumber,
            ReplacementSaleGrandTotal = replacementGrandTotal,
            ReplacementSku           = replacementVariant.Sku,
            ReplacementProductName   = replacementVariant.Product.Name,
            ReplacementQuantity      = request.ReplacementQuantity,
            ReplacementUnitPrice     = replacementVariant.SellingPrice,
            ReplacementGstAmount     = replacementGstAmount,
            ExchangeCreditApplied    = actualCreditApplied,
            AmountCustomerPaid       = extraTenders.Sum(t => t.Amount),
            AmountRefundedToCustomer = actualLeftoverRefunded,
            DuesLowered              = duesLowered,
            LeftoverRefundMode       = leftoverOwed > 0m ? request.LeftoverRefundMode : null
        };

        // 16. Persist the replayable response into the SAME claimed posted_operations
        //     row (mirrors CompleteSale_Handler exactly), before the final commit so
        //     it lands atomically with the exchange posting - a committed exchange
        //     always has a non-empty ResponseJson for any future replay to read.
        if (operationKey is not null)
        {
            var stored = await _context.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE posted_operations
                SET ""ResponseJson"" = {JsonSerializer.Serialize(response)}, ""UpdatedAt"" = {DateTime.UtcNow}
                WHERE ""TenantId"" = {tenantId} AND ""OperationKey"" = {operationKey}", cancellationToken);

            if (stored != 1)
                throw new InvalidOperationException("Operation key row was not found when storing the response.");
        }

        // 17. Single atomic commit - return leg, settlements, sale leg, and the
        //     idempotency response all together.
        await _context.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
            await transaction.CommitAsync(cancellationToken);

        return Result<ProcessExchange_Response>.Success(response);
    }

    /// <summary>
    /// C4 P0-5 token checks, identical to ProcessReturn_Handler's private method of
    /// the same name (duplicated rather than shared, to keep ProcessReturn_Handler
    /// untouched and already-verified). Returns null when valid, otherwise a
    /// cashier-readable reason. Consumption itself is done atomically by
    /// ReturnPostingService.PostAsync.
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

    private const string OperationTypeName = "ProcessExchange";

    private static string ComputeFingerprint(ProcessExchange_Command r)
    {
        static string Q(string? s) => s is null ? "null" : JsonSerializer.Serialize(s);
        static string D(decimal? v) => v.HasValue
            ? v.Value.ToString("0.############################", CultureInfo.InvariantCulture)
            : "null";

        var sb = new StringBuilder();
        sb.Append("orig=").Append(r.OriginalSaleId.ToString("D")).Append('|');
        foreach (var i in r.ReturnItems)
        {
            sb.Append("ret=").Append(i.SaleItemId.ToString("D")).Append(',')
              .Append(D(i.ReturnQuantity)).Append('|');
        }
        sb.Append("repl=").Append(r.ReplacementProductVariantId.ToString("D")).Append(',')
          .Append(D(r.ReplacementQuantity)).Append('|');
        sb.Append("reason=").Append(Q(r.ReturnReason?.Trim())).Append('|');
        sb.Append("notes=").Append(Q(r.Notes?.Trim())).Append('|');
        sb.Append("apptok=").Append(r.ReturnApprovalTokenId?.ToString("D") ?? "null").Append('|');
        foreach (var p in r.Payments)
        {
            sb.Append("pay=").Append((int)p.PaymentMode).Append(',')
              .Append(D(p.Amount)).Append(',')
              .Append(Q(p.ReferenceNumber?.Trim())).Append('|');
            sb.Append("cash_recv=").Append(D(p.CashReceived)).Append('|');
            sb.Append("cash_appl=").Append(D(p.CashApplied)).Append('|');
            sb.Append("change=").Append(D(p.ChangeGiven)).Append('|');
            sb.Append("operator=").Append(Q(p.Operator?.Trim())).Append('|');
        }
        sb.Append("leftmode=").Append(r.LeftoverRefundMode?.ToString() ?? "null").Append('|');
        sb.Append("leftref=").Append(Q(r.LeftoverReferenceNumber?.Trim())).Append('|');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
}
