using BoutiquePOS.Application.Common.Shifts;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Rates;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BoutiquePOS.Application.Features.Billing.CompleteSale;

// -- Request shapes ---------------------------------------------------------
public class CompleteSaleLineInput
{
    public Guid ProductVariantId { get; set; }
    public decimal Quantity { get; set; }
    public DiscountType? LineDiscountType { get; set; }
    public decimal? LineDiscountValue { get; set; }

    // C4 P0-5 (DEC-06 #2): manual selling price for this line. Null = catalogue
    // SellingPrice. Any non-null value is an override and requires a manager
    // approval token whose payload hash includes this price.
    public decimal? OverrideUnitPrice { get; set; }

    // W1 slice 7c (NR-06): selling rate slot 1-5 for this line. Null = catalogue SellingPrice.
    // The server takes the price from the item's rate; an override (above) still needs approval.
    public int? RateSlot { get; set; }

    // W2 slice 4a (GAP-W1-026): sell in one of the item's units (for example 2 TIN of 20 LTR).
    // UnitId = the unit, EnteredQuantity = the quantity in that unit. The server converts it
    // exactly; Quantity must then be the base quantity (2 TIN -> 40). Null = base unit, as before.
    public Guid? UnitId { get; set; }
    public decimal? EnteredQuantity { get; set; }

    // W2 slice 6b (NR-09, DEC-02 default): this line converts an estimate line. Quantity, unit and
    // rate must be the estimate's; the line is priced at the estimate's saved price. Each estimate
    // line converts at most once.
    public Guid? EstimateLineId { get; set; }
}

public class CompleteSalePaymentInput
{
    public PaymentMode PaymentMode { get; set; }
    public decimal Amount { get; set; }
    public string? ReferenceNumber { get; set; }
    // C3 DEC-04: tender accounting. Cash only; null for UPI/Card.
    public decimal? CashReceived { get; set; }
    public decimal? CashApplied { get; set; }
    public decimal? ChangeGiven { get; set; }
    // C3 DEC-04: operator / approval code for UPI or Card.
    public string? Operator { get; set; }
}

public class CompleteSale_Command : IRequest<Result<CompleteSale_Response>>
{
    public Guid? CustomerId { get; set; }
    public string? CustomerReference { get; set; }
    public List<CompleteSaleLineInput> Items { get; set; } = new();
    public DiscountType? InvoiceDiscountType { get; set; }
    public decimal? InvoiceDiscountValue { get; set; }
    public List<CompleteSalePaymentInput> Payments { get; set; } = new();

    [System.Text.Json.Serialization.JsonIgnore]
    public string? OperationKey { get; set; }
    public decimal? AcknowledgedGrandTotal { get; set; }

    // C3 DEC-06: single-use approval token issued by /api/manager-approval/verify-pin.
    // Required only when a percentage discount exceeds the cashier limit (10%).
    // Token is consumed inside the sale transaction; a consumed or expired token
    // rejects the sale with a specific error code.
    public Guid? ManagerApprovalTokenId { get; set; }

    // C4 Phase D: credit sale. When true, Payments contains only actual tenders
    // (cash/UPI/card) and the difference (GrandTotal - tendersSum) becomes a
    // CustomerLedger debit. Payments sum must be strictly less than GrandTotal.
    // CreditApprovalTokenId is only needed when the credit portion exceeds the
    // customer's available limit (owner decision 5: block by default, allow with
    // specific manager approval). See C4 ADR 004 D3, D4, D10.
    public bool IsCreditSale { get; set; }
    public Guid? CreditApprovalTokenId { get; set; }
}

// -- Response shapes --------------------------------------------------------
public class CompleteSaleItemResponse
{
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    // C4 P0-5: catalogue price when the line was sold at an overridden price.
    public decimal? ListUnitPrice { get; set; }
    public string? RateName { get; set; } // W1 slice 7c: selling rate used (null = selling price)
    // W2 slice 4a: unit the line was sold in (null = base unit).
    public string? EnteredUnitCode { get; set; }
    public decimal? EnteredQuantity { get; set; }
    public decimal LineDiscountAmount { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal GstRate { get; set; }
    public decimal GstAmount { get; set; }
    public decimal LineTotal { get; set; }
}

public class CompleteSalePaymentResponse
{
    public PaymentMode PaymentMode { get; set; }
    public decimal Amount { get; set; }
    public string? ReferenceNumber { get; set; }
    public decimal? CashReceived { get; set; }
    public decimal? CashApplied { get; set; }
    public decimal? ChangeGiven { get; set; }
    public string? Operator { get; set; }
    public bool IsManual { get; set; } = true;
}

public class CompleteSale_Response
{
    public Guid SaleId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime InvoiceDate { get; set; }
    public Guid? CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public List<CompleteSaleItemResponse> Items { get; set; } = new();
    public decimal SubTotal { get; set; }
    public decimal ItemDiscountTotal { get; set; }
    public decimal InvoiceDiscountAmount { get; set; }
    public decimal TaxableTotal { get; set; }
    public decimal GstTotal { get; set; }
    public decimal GrandTotal { get; set; }
    public List<CompleteSalePaymentResponse> Payments { get; set; } = new();

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsReplay { get; set; }
}

// -- Validator --------------------------------------------------------------
public class CompleteSale_Validator : AbstractValidator<CompleteSale_Command>
{
    public CompleteSale_Validator()
    {
        RuleFor(x => x.Items).NotEmpty().WithMessage("At least one item is required.");
        RuleFor(x => x.Items)
            .Must(items => items == null || items.Select(i => i.ProductVariantId).Distinct().Count() == items.Count)
            .WithMessage("Duplicate product variant lines in a sale are not permitted.");
        
        RuleForEach(x => x.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.Quantity)
                .GreaterThan(0).WithMessage("Quantity must be greater than zero.")
                .Must(q => decimal.Round(q, 3) == q).WithMessage("Quantity cannot have more than 3 decimal places.");
            item.RuleFor(i => i.OverrideUnitPrice!.Value)
                .GreaterThan(0).WithMessage("Override price must be greater than zero.")
                .Must(p => decimal.Round(p, 2) == p).WithMessage("Override price cannot have more than 2 decimal places.")
                .LessThanOrEqualTo(10000000m).WithMessage("Override price exceeds the permitted maximum.")
                .When(i => i.OverrideUnitPrice.HasValue);
            item.RuleFor(i => i.RateSlot!.Value)
                .InclusiveBetween(1, 5).WithMessage("Rate must be between 1 and 5.")
                .When(i => i.RateSlot.HasValue);
        });
        
        // C4 final run, G-02: a credit sale may be wholly on credit (ADR-004 D10: no
        // payment split for the credit portion). Ordinary sales still need a payment.
        RuleFor(x => x.Payments).NotEmpty().WithMessage("At least one payment is required.")
            .When(x => !x.IsCreditSale);
        
        RuleFor(x => x.CustomerReference)
            .MaximumLength(200).WithMessage("Customer reference must not exceed 200 characters.")
            .When(x => x.CustomerReference != null);
            
        RuleFor(x => x.OperationKey)
            .NotEmpty().WithMessage("Idempotency-Key is required for financial posting.")
            .Length(8, 64).WithMessage("Idempotency-Key must be 8 to 64 characters.")
            .Matches("^[A-Za-z0-9_-]+$").WithMessage("Idempotency-Key may contain only letters, digits, hyphen and underscore.");
    }
}

// -- Handler ----------------------------------------------------------------
public class CompleteSale_Handler : IRequestHandler<CompleteSale_Command, Result<CompleteSale_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext _currentUserContext;
    private readonly IInvoiceNumberGenerator _invoiceNumberGenerator;
    private readonly IAuditLogService _auditLog;
    private readonly IStoreCreditService _storeCredit;

    public CompleteSale_Handler(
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

    public async Task<Result<CompleteSale_Response>> Handle(
        CompleteSale_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        // C4 final run, G-05 (maintainer decision 09 Dec 2026): credit sales are
        // Owner/Manager only. The sales endpoint stays open to cashiers for ordinary
        // sales, so the rule is enforced here - first, before any key is claimed or
        // anything is read or posted.
        if (request.IsCreditSale && !RoleNames.IsManagerOrAbove(_currentUserContext.Role))
            return Result<CompleteSale_Response>.Failure(
                "Only an owner or manager can complete a credit sale.", "credit_sale_forbidden");

        await using var transaction = _context.Database.CurrentTransaction is null
            ? await _context.Database.BeginTransactionAsync(cancellationToken)
            : null;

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
                    return Result<CompleteSale_Response>.Failure(
                        "This Idempotency-Key was already used with a different request.", "operation_key_conflict");

                if (string.IsNullOrEmpty(existing.ResponseJson))
                    throw new InvalidOperationException("Stored response for this operation key is empty.");

                var replay = JsonSerializer.Deserialize<CompleteSale_Response>(existing.ResponseJson)
                    ?? throw new InvalidOperationException("Stored response for this operation key could not be read.");
                replay.IsReplay = true;
                return Result<CompleteSale_Response>.Success(replay);
            }
        }

        Domain.Entities.Customer.Customer? customer = null;
        if (request.CustomerId.HasValue)
        {
            customer = await _context.Customers
                .FirstOrDefaultAsync(c => c.Id == request.CustomerId.Value
                                       && c.TenantId == tenantId
                                       && c.IsActive,
                                     cancellationToken);

            if (customer is null)
                return Result<CompleteSale_Response>.Failure(
                    "Selected customer not found or does not belong to this store.");
        }

        var variantIds = request.Items.Select(i => i.ProductVariantId).Distinct().ToList();

        var variants = await _context.ProductVariants
            .Include(v => v.Product)
            .Include(v => v.InventoryStock)
            .Where(v => v.TenantId == tenantId && variantIds.Contains(v.Id))
            .ToListAsync(cancellationToken);

        var variantMap = variants.ToDictionary(v => v.Id);

        // W2 slice 4a (GAP-W1-026): lines typed in another unit are converted on the server; the
        // base quantity sent must match, so prices, stock, approvals and replay all use one value.
        var lineUnits = new Dictionary<Guid, BoutiquePOS.Application.Features.Units.LineUnitSnapshot>();
        foreach (var item in request.Items.Where(i => i.UnitId.HasValue && !i.EstimateLineId.HasValue))
        {
            var (baseQuantity, snapshot, unitError) = await BoutiquePOS.Application.Features.Units.LineUnits.ResolveForSaleAsync(
                _context, tenantId, item.ProductVariantId, item.UnitId!.Value, item.EnteredQuantity, cancellationToken);
            if (unitError is not null)
                return Result<CompleteSale_Response>.Failure(unitError, "invalid_unit");
            if (baseQuantity != item.Quantity)
                return Result<CompleteSale_Response>.Failure(
                    $"{item.EnteredQuantity} {snapshot!.Code} is {baseQuantity} in the base unit, not {item.Quantity}. Please re-add the line.",
                    "unit_quantity_mismatch");
            lineUnits[item.ProductVariantId] = snapshot!;
        }

        // W2 slice 5: a line in the base unit must fit that unit's decimal places (PCS = whole
        // numbers, LTR = 2 decimals). Before, only the screen stopped "1.5 PCS". Items with no unit
        // set up keep the general rule (at most 3 decimals, validator).
        var baseUnitLines = request.Items.Where(i => !i.UnitId.HasValue).Select(i => i.ProductVariantId).ToList();
        if (baseUnitLines.Count > 0)
        {
            var baseUnits = await _context.ProductVariantUnits.AsNoTracking()
                .Where(u => u.TenantId == tenantId && u.IsBase && baseUnitLines.Contains(u.ProductVariantId))
                .Select(u => new { u.ProductVariantId, u.UnitOfMeasure.Code, u.UnitOfMeasure.DecimalPlaces })
                .ToListAsync(cancellationToken);
            foreach (var b in baseUnits)
            {
                var quantity = request.Items.First(i => i.ProductVariantId == b.ProductVariantId && !i.UnitId.HasValue).Quantity;
                if (decimal.Round(quantity, b.DecimalPlaces) != quantity)
                    return Result<CompleteSale_Response>.Failure(
                        $"{quantity} {b.Code} is not allowed: {b.Code} allows {b.DecimalPlaces} decimal places.",
                        "invalid_quantity");
            }
        }

        foreach (var item in request.Items)
        {
            if (!variantMap.TryGetValue(item.ProductVariantId, out var variant) || !variant.IsActive || !variant.Product.IsActive)
                return Result<CompleteSale_Response>.Failure(
                    $"Product variant {item.ProductVariantId} not found or is inactive.");

            var available = variant.InventoryStock?.QuantityOnHand ?? 0;
            if (available < item.Quantity)
                return Result<CompleteSale_Response>.Failure(
                    $"Insufficient stock for {variant.Product.Name} ({variant.Sku}): requested {item.Quantity}, only {available} available.");
        }

        // W1 slice 7c (NR-06): list price of each line = the item's selling rate in the chosen slot,
        // or the catalogue SellingPrice when no rate is chosen. The price comes from the database only.
        var listPrices = request.Items.ToDictionary(i => i.ProductVariantId, i => variantMap[i.ProductVariantId].SellingPrice);
        var rateNames = new Dictionary<Guid, string>();
        // W2 slice 6b: estimate lines keep the rate the estimate was priced with (checked below).
        var rateLines = request.Items.Where(i => i.RateSlot.HasValue && !i.EstimateLineId.HasValue).ToList();
        if (rateLines.Count > 0)
        {
            if (!RoleNames.IsManagerOrAbove(_currentUserContext.Role)
                && !await BillingRates.CashierMayChooseAsync(_context, tenantId, cancellationToken))
                return Result<CompleteSale_Response>.Failure(
                    "Only an owner or manager can choose a selling rate.", "rate_choice_not_allowed");

            var rateVariantIds = rateLines.Select(i => i.ProductVariantId).ToList();
            var rates = await _context.VariantRates.AsNoTracking()
                .Where(r => r.TenantId == tenantId && rateVariantIds.Contains(r.ProductVariantId))
                .ToListAsync(cancellationToken);
            foreach (var item in rateLines)
            {
                var slot = item.RateSlot!.Value;
                var variant = variantMap[item.ProductVariantId];
                var name = await BillingRates.NameAsync(_context, tenantId, slot, cancellationToken);
                var rate = rates.FirstOrDefault(r => r.ProductVariantId == item.ProductVariantId && r.Slot == slot);
                if (rate is null || rate.Price <= 0m)
                    return Result<CompleteSale_Response>.Failure(
                        $"{variant.Product.Name} ({variant.Sku}) has no {name}.", "rate_not_set");
                listPrices[item.ProductVariantId] = rate.Price;
                rateNames[item.ProductVariantId] = name;
            }
        }

        // W2 slice 6b (NR-09; check W2-01): converting estimate lines. The lines are locked in a fixed
        // order for this transaction, so two tills cannot convert the same line; a converted line,
        // a closed estimate or a line that differs from the estimate is refused. The bill line takes
        // the estimate's saved price, rate and unit (factor as saved), even if they changed since.
        var estimateLines = new Dictionary<Guid, BoutiquePOS.Domain.Entities.Estimates.EstimateLine>();
        BoutiquePOS.Domain.Entities.Estimates.Estimate? convertingEstimate = null;
        var estimateItems = request.Items.Where(i => i.EstimateLineId.HasValue).ToList();
        if (estimateItems.Count > 0)
        {
            var lineIds = estimateItems.Select(i => i.EstimateLineId!.Value).Distinct().OrderBy(id => id).ToArray();
            if (lineIds.Length != estimateItems.Count)
                return Result<CompleteSale_Response>.Failure("An estimate line can be on the bill only once.", "estimate_line_mismatch");

            var locked = await _context.EstimateLines
                .FromSqlInterpolated($@"SELECT * FROM estimate_lines WHERE ""Id"" = ANY({lineIds}) AND ""TenantId"" = {tenantId} ORDER BY ""Id"" FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(cancellationToken);
            var estimateIds = locked.Select(l => l.EstimateId).Distinct().ToList();
            if (locked.Count != lineIds.Length || estimateIds.Count != 1)
                return Result<CompleteSale_Response>.Failure(
                    "Estimate lines not found. Load lines from one estimate at a time.", "estimate_line_mismatch");

            convertingEstimate = await _context.Estimates
                .FirstOrDefaultAsync(e => e.Id == estimateIds[0] && e.TenantId == tenantId, cancellationToken);
            if (convertingEstimate is null
                || !await BoutiquePOS.Application.Features.Organization.ShopScopeService.CanViewRecordAsync(
                    _context, tenantId, _currentUserContext.UserId, _currentUserContext.Role, convertingEstimate.ShopId, cancellationToken))
                return Result<CompleteSale_Response>.Failure("Estimate not found.", "estimate_line_mismatch");
            if (convertingEstimate.Status is BoutiquePOS.Domain.Entities.Estimates.EstimateStatus.Converted
                                          or BoutiquePOS.Domain.Entities.Estimates.EstimateStatus.Cancelled)
                return Result<CompleteSale_Response>.Failure(
                    $"Estimate {convertingEstimate.EstimateNumber} is closed.", "estimate_closed");

            foreach (var item in estimateItems)
            {
                var line = locked.Single(l => l.Id == item.EstimateLineId);
                if (line.ConvertedSaleId is not null)
                    return Result<CompleteSale_Response>.Failure(
                        $"Line {line.LineNumber} of {convertingEstimate.EstimateNumber} is already on another bill.", "estimate_line_converted");
                if (line.ProductVariantId != item.ProductVariantId || line.Quantity != item.Quantity
                    || line.EnteredUnitId != item.UnitId || line.RateSlot != item.RateSlot || item.OverrideUnitPrice.HasValue)
                    return Result<CompleteSale_Response>.Failure(
                        $"Line {line.LineNumber} of {convertingEstimate.EstimateNumber} must be billed as in the estimate. Change the estimate or bill the item separately.",
                        "estimate_line_mismatch");

                listPrices[item.ProductVariantId] = line.UnitPrice;
                if (line.RateName is not null)
                    rateNames[item.ProductVariantId] = line.RateName;
                if (line.EnteredUnitCode is not null && line.EnteredUnitFactor is not null && line.EnteredQuantity is not null)
                    lineUnits[item.ProductVariantId] = new BoutiquePOS.Application.Features.Units.LineUnitSnapshot(
                        line.EnteredUnitCode, line.EnteredUnitFactor.Value, line.EnteredQuantity.Value);
                estimateLines[item.ProductVariantId] = line;
            }
        }

        // C4 P0-5 (DEC-06 #2): manual price override. Re-validated here because the
        // handler is the authority (the validator only runs through the pipeline).
        foreach (var item in request.Items.Where(i => i.OverrideUnitPrice.HasValue))
        {
            var p = item.OverrideUnitPrice!.Value;
            if (p <= 0m || decimal.Round(p, 2) != p || p > 10000000m)
                return Result<CompleteSale_Response>.Failure(
                    "Override price must be greater than zero with at most 2 decimal places.",
                    "price_override_invalid");
        }
        var overriddenLines = request.Items.Where(i => i.OverrideUnitPrice.HasValue).ToList();

        var calcLines = request.Items.Select(i =>
        {
            var v = variantMap[i.ProductVariantId];
            return new SaleCalculator.SaleLineCalcInput(
                v.Id, i.Quantity, i.OverrideUnitPrice ?? listPrices[i.ProductVariantId], v.Product.GstRate, v.Product.IsTaxInclusive, i.LineDiscountType, i.LineDiscountValue);
        }).ToList();

        var calc = SaleCalculator.CalculateSale(calcLines, request.InvoiceDiscountType, request.InvoiceDiscountValue);

        if (request.AcknowledgedGrandTotal.HasValue
            && decimal.Round(request.AcknowledgedGrandTotal.Value, 2) != decimal.Round(calc.GrandTotal, 2))
        {
            return Result<CompleteSale_Response>.Failure(
                $"The bill total has changed to {calc.GrandTotal:0.00} since this draft was prepared. Acknowledge the new total before completing the sale.",
                "reprice_acknowledgement_required");
        }

        // C4 Phase D: credit sale branch.
        decimal creditPortion = 0m;
        Guid? creditApprovalTokenId = null;
        if (request.IsCreditSale)
        {
            if (!request.CustomerId.HasValue)
                return Result<CompleteSale_Response>.Failure(
                    "A credit sale requires an identified customer.");

            var tendersForCredit = request.Payments
                .Select(p => new PaymentValidator.PaymentSplitInput(
                    p.PaymentMode, p.Amount, p.ReferenceNumber,
                    p.CashReceived, p.CashApplied, p.ChangeGiven, p.Operator))
                .ToList();

            var creditTenderError = PaymentValidator.GetCreditSaleValidationError(calc.GrandTotal, tendersForCredit);
            if (creditTenderError != null)
                return Result<CompleteSale_Response>.Failure(creditTenderError);

            creditPortion = calc.GrandTotal - tendersForCredit.Sum(t => t.Amount);
            if (creditPortion <= 0m)
                return Result<CompleteSale_Response>.Failure(
                    "Credit sale must leave a positive credit portion. Use IsCreditSale = false for fully-tendered sales.");

            var customerIdForCheck = request.CustomerId.Value;
            var approvedLimit = await _context.CreditLimitApprovals
                .Where(a => a.CustomerId == customerIdForCheck
                         && a.State == BoutiquePOS.Domain.Enums.CreditLimitApprovalState.Approved)
                .OrderByDescending(a => a.ApprovedAt)
                .Select(a => a.ApprovedAmount)
                .FirstOrDefaultAsync(cancellationToken);

            if (!approvedLimit.HasValue || approvedLimit.Value <= 0m)
                return Result<CompleteSale_Response>.Failure(
                    "Customer does not have an approved credit limit.");

            var currentExposure = await _context.CustomerLedgers
                .Where(l => l.CustomerId == customerIdForCheck
                         && l.State == BoutiquePOS.Domain.Enums.CustomerLedgerState.Posted)
                .SumAsync(l => (decimal?)l.AmountDelta, cancellationToken) ?? 0m;

            var projectedExposure = currentExposure + creditPortion;
            if (projectedExposure > approvedLimit.Value)
            {
                if (!request.CreditApprovalTokenId.HasValue)
                    return Result<CompleteSale_Response>.Failure(
                        $"Credit limit would be exceeded. Projected {projectedExposure:F2}, limit {approvedLimit.Value:F2}. A manager CreditLimitException token is required.",
                        "credit_limit_exceeded");

                var tokenId = request.CreditApprovalTokenId.Value;
                var token = await _context.ApprovalTokens
                    .FirstOrDefaultAsync(t => t.Id == tokenId
                        && t.TenantId == tenantId
                        && t.Purpose == BoutiquePOS.Domain.Enums.ApprovalPurpose.CreditLimitException
                        && t.ConsumedAt == null
                        && t.ExpiresAt > DateTime.UtcNow, cancellationToken);
                if (token is null)
                    return Result<CompleteSale_Response>.Failure(
                        "CreditLimitException token is missing, expired, wrong purpose, or already consumed.");

                // W4 slice 7 (CTL-07, CTL-09): the approval is for this user, this customer, this credit amount,
                // this balance and this limit only. Before W4 any unexpired token of this purpose was accepted.
                if (token.CashierUserId != _currentUserContext.UserId
                    || !string.Equals(token.ApprovedPayloadHash,
                           ApprovalPayloadHasher.ComputeCreditLimitExceptionHash(customerIdForCheck, creditPortion, projectedExposure, approvedLimit.Value),
                           StringComparison.OrdinalIgnoreCase))
                    return Result<CompleteSale_Response>.Failure(
                        "The over-limit approval does not match this sale (person, customer, credit amount, balance or limit changed). Ask for approval again.",
                        "credit_approval_invalid");

                token.ConsumedAt = DateTime.UtcNow;
                creditApprovalTokenId = tokenId;
            }
        }
        var paymentInputs = request.Payments
            .Select(p => new PaymentValidator.PaymentSplitInput(
                p.PaymentMode,
                p.Amount,
                p.ReferenceNumber,
                p.CashReceived,
                p.CashApplied,
                p.ChangeGiven,
                p.Operator))
            .ToList();

        if (!request.IsCreditSale)
        {
            var reconciliationError = PaymentValidator.GetReconciliationError(calc.GrandTotal, paymentInputs);
            if (reconciliationError != null)
                return Result<CompleteSale_Response>.Failure(reconciliationError);
        }

        // C3 DEC-06 + Item 2 correction: server-side discount threshold enforcement.
        // The gate compares TOTAL effective discount (line + invoice, whether
        // expressed as percentage or fixed amount) against gross subtotal. This
        // closes the fixed-amount bypass and the stacked-percentage bypass.
        // The frontend also gates this, but the server is authoritative.
        const decimal CashierDiscountLimitPct = 10m;
        bool requiresManagerApproval = false;
        string? approvalReason = null;

        var totalDiscount = calc.ItemDiscountTotal + calc.InvoiceDiscountAmount;
        // calc.SubTotal in SaleCalculationResult is post-discount/post-tax (= grand total),
        // so reconstruct pure gross from line subtotals for the effective % denominator.
        var grossSubTotal = calc.Lines.Sum(l => l.LineSubtotal);
        var effectiveDiscountPct = grossSubTotal == 0m
            ? 0m
            : (totalDiscount / grossSubTotal) * 100m;

        if (effectiveDiscountPct > CashierDiscountLimitPct)
        {
            requiresManagerApproval = true;
            approvalReason = $"Combined effective discount of {effectiveDiscountPct:0.##}% (line + invoice) exceeds the {CashierDiscountLimitPct:0.#}% cashier limit.";
        }

        // C4 P0-5 (DEC-06 #2): any manual price override needs manager approval,
        // whatever the caller's role (an owner approves their own via PIN, DEC-06 #5).
        // One sale-approval token covers both the discount and the override; its
        // payload hash binds each overridden line's price.
        if (overriddenLines.Count > 0)
        {
            requiresManagerApproval = true;
            var overrideReason = $"Manual price override on {overriddenLines.Count} line(s).";
            approvalReason = approvalReason is null ? overrideReason : $"{approvalReason} {overrideReason}";
        }

        ApprovalToken? approvalToken = null;
        if (requiresManagerApproval)
        {
            if (!request.ManagerApprovalTokenId.HasValue)
            {
                return Result<CompleteSale_Response>.Failure(
                    $"Manager approval required: {approvalReason}",
                    "manager_approval_required");
            }

            var tokenId = request.ManagerApprovalTokenId.Value;
            approvalToken = await _context.ApprovalTokens
                .FirstOrDefaultAsync(t => t.Id == tokenId, cancellationToken);

            if (approvalToken is null)
                return Result<CompleteSale_Response>.Failure(
                    "Approval token not found.", "approval_token_invalid");
            if (approvalToken.ConsumedAt.HasValue)
                return Result<CompleteSale_Response>.Failure(
                    "Approval token has already been used.", "approval_token_consumed");
            if (approvalToken.ExpiresAt < DateTime.UtcNow)
                return Result<CompleteSale_Response>.Failure(
                    "Approval token has expired. Request fresh manager approval.", "approval_token_expired");
            if (approvalToken.CashierUserId != _currentUserContext.UserId)
                return Result<CompleteSale_Response>.Failure(
                    "Approval token belongs to a different cashier.", "approval_token_wrong_cashier");

            // C3 follow-up (reviewer 2026-11-09): legacy tokens with no payload hash
            // are rejected. A token without a hash cannot prove which financial
            // payload was approved, so it must not authorise an approval-controlled
            // sale. This closes the null-hash bypass.
            if (string.IsNullOrEmpty(approvalToken.ApprovedPayloadHash))
                return Result<CompleteSale_Response>.Failure(
                    "Approval token is missing its financial payload binding. Request fresh manager approval.",
                    "approval_token_missing_payload_hash");

            var expectedHash = ApprovalPayloadHasher.ComputeHash(ApprovalPurpose.SaleDiscount, 
                request.Items.Select(i => new ApprovalPayloadHasher.LineInput(
                    i.ProductVariantId, i.Quantity, i.LineDiscountType, i.LineDiscountValue, i.OverrideUnitPrice)),
                request.InvoiceDiscountType,
                request.InvoiceDiscountValue,
                request.AcknowledgedGrandTotal ?? 0m);

            if (!string.Equals(expectedHash, approvalToken.ApprovedPayloadHash, StringComparison.OrdinalIgnoreCase))
                return Result<CompleteSale_Response>.Failure(
                    "The cart has changed since manager approval. Request fresh approval.",
                    "manager_approval_payload_mismatch");
        }

        // C4 P0-6: cash must be taken against the cashier's open shift.
        // W2 slice 2a: once the group uses shops, every sale needs a shift at a shop and
        // Sell in that shop; shop and counter are taken from that shift on the server.
        var (postingScope, shiftError, shiftErrorCode) = await ShiftGuard.ResolveScopeForPostingAsync(
            _context, tenantId, _currentUserContext.UserId, _currentUserContext.Role,
            isCash: request.Payments.Any(p => p.PaymentMode == PaymentMode.Cash),
            new[] { ShopCapability.Sell }, documentShopId: null,
            cancellationToken);
        if (shiftError is not null)
            return Result<CompleteSale_Response>.Failure(shiftError, shiftErrorCode!);
        var shiftId = postingScope!.ShiftId;

        // W2 slice 6b: an estimate made for a shop is billed in that shop.
        if (convertingEstimate?.ShopId is Guid estimateShop && postingScope.ShopId is Guid billShop && estimateShop != billShop)
            return Result<CompleteSale_Response>.Failure(
                $"Estimate {convertingEstimate.EstimateNumber} belongs to another shop. It can only be billed there.", ShiftGuard.WrongShopCode);

        var postInput = new SalePostingService.Input(
            TenantId: tenantId,
            CashierUserId: _currentUserContext.UserId,
            ShiftId: shiftId,
            CustomerId: request.CustomerId,
            CustomerReference: request.CustomerReference,
            Customer: customer,
            VariantMap: variantMap,
            Items: request.Items.Select(i => new SalePostingService.LineInput(
                i.ProductVariantId, i.Quantity, i.LineDiscountType, i.LineDiscountValue, i.OverrideUnitPrice,
                ListUnitPrice: listPrices[i.ProductVariantId],                     // W1 slice 7c
                RateSlot: i.RateSlot,
                RateName: rateNames.GetValueOrDefault(i.ProductVariantId),
                Unit: lineUnits.GetValueOrDefault(i.ProductVariantId))).ToList(),
            Payments: request.Payments.Select(p => new SalePostingService.PaymentInput(
                p.PaymentMode, p.Amount, p.ReferenceNumber, p.CashReceived, p.CashApplied, p.ChangeGiven, p.Operator)).ToList(),
            InvoiceDiscountType: request.InvoiceDiscountType,
            InvoiceDiscountValue: request.InvoiceDiscountValue,
            Calc: calc,
            IsCreditSale: request.IsCreditSale,
            CreditPortion: creditPortion,
            CreditApprovalTokenId: creditApprovalTokenId,
            ApprovalToken: approvalToken,
            ShopId: postingScope.ShopId,
            CounterId: postingScope.CounterId);

        var postResult = await SalePostingService.PostAsync(
            _context, _invoiceNumberGenerator, _auditLog, _storeCredit, postInput, cancellationToken);
        if (!postResult.IsSuccess)
            return postResult.Code is { } postCode ? Result<CompleteSale_Response>.Failure(postResult.Error!, postCode) : Result<CompleteSale_Response>.Failure(postResult.Error!);

        var sale = postResult.Data!.Sale;
        var saleItems = postResult.Data!.SaleItems;
        var invoice = postResult.Data!.Invoice;
        var invoiceNumber = postResult.Data!.InvoiceNumber;

        // W2 slice 6b: mark the converted estimate lines and the estimate's state, in this transaction.
        if (convertingEstimate is not null)
        {
            var convertedAt = DateTime.UtcNow;
            foreach (var line in estimateLines.Values)
            {
                line.ConvertedSaleId = sale.Id;
                line.ConvertedAt = convertedAt;
            }
            var allLines = await _context.EstimateLines
                .Where(l => l.EstimateId == convertingEstimate.Id && l.TenantId == tenantId)
                .ToListAsync(cancellationToken);
            convertingEstimate.Status = allLines.All(l => l.ConvertedSaleId is not null)
                ? BoutiquePOS.Domain.Entities.Estimates.EstimateStatus.Converted
                : BoutiquePOS.Domain.Entities.Estimates.EstimateStatus.PartlyConverted;
            convertingEstimate.Version += 1;
            convertingEstimate.UpdatedAt = convertedAt;
        }

        var response = new CompleteSale_Response
        {
            SaleId = sale.Id,
            InvoiceNumber = invoiceNumber,
            InvoiceDate = invoice.InvoiceDate.ToDateTime(TimeOnly.MinValue),
            CustomerId = request.CustomerId,
            CustomerName = customer?.Name,
            Items = saleItems.Select(si => new CompleteSaleItemResponse
            {
                ProductName = variantMap[si.ProductVariantId].Product.Name,
                Sku = variantMap[si.ProductVariantId].Sku,
                Quantity = si.Quantity,
                UnitPrice = si.UnitPrice,
                ListUnitPrice = si.ListUnitPriceSnapshot,
                RateName = si.RateNameSnapshot,
                EnteredUnitCode = si.EnteredUnitCode,
                EnteredQuantity = si.EnteredQuantity,
                LineDiscountAmount = si.LineDiscountAmount,
                TaxableAmount = si.TaxableAmount,
                GstRate = si.GstRate,
                GstAmount = si.GstAmount,
                LineTotal = si.LineTotal
            }).ToList(),
            SubTotal = calc.SubTotal,
            ItemDiscountTotal = calc.ItemDiscountTotal,
            InvoiceDiscountAmount = calc.InvoiceDiscountAmount,
            TaxableTotal = calc.TaxableTotal,
            GstTotal = calc.GstTotal,
            GrandTotal = calc.GrandTotal,
            Payments = request.Payments.Select(p => new CompleteSalePaymentResponse
            {
                PaymentMode = p.PaymentMode,
                Amount = p.Amount,
                ReferenceNumber = p.ReferenceNumber,
                CashReceived = p.CashReceived,
                CashApplied = p.CashApplied,
                ChangeGiven = p.ChangeGiven,
                Operator = p.Operator,
                IsManual = true
            }).ToList()
        };

        if (operationKey is not null)
        {
            var stored = await _context.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE posted_operations
                SET ""ResponseJson"" = {JsonSerializer.Serialize(response)}, ""UpdatedAt"" = {DateTime.UtcNow}
                WHERE ""TenantId"" = {tenantId} AND ""OperationKey"" = {operationKey}", cancellationToken);

            if (stored != 1)
                throw new InvalidOperationException("Operation key row was not found when storing the response.");
        }

        await _context.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
            await transaction.CommitAsync(cancellationToken);
        return Result<CompleteSale_Response>.Success(response);
    }

    private const string OperationTypeName = "CompleteSale";

    private static string ComputeFingerprint(CompleteSale_Command r)
    {
        static string Q(string? s) => s is null ? "null" : JsonSerializer.Serialize(s);
        static string D(decimal? v) => v.HasValue
            ? v.Value.ToString("0.############################", CultureInfo.InvariantCulture)
            : "null";

        var sb = new StringBuilder();
        sb.Append("cust=").Append(r.CustomerId?.ToString("D") ?? "null").Append('|');
        sb.Append("ref=").Append(Q(r.CustomerReference?.Trim())).Append('|');
        sb.Append("idt=").Append(r.InvoiceDiscountType?.ToString() ?? "null").Append('|');
        sb.Append("idv=").Append(D(r.InvoiceDiscountValue)).Append('|');
        foreach (var i in r.Items)
        {
            sb.Append("item=").Append(i.ProductVariantId.ToString("D")).Append(',')
              .Append(i.Quantity).Append(',')
              .Append(i.LineDiscountType?.ToString() ?? "null").Append(',')
              .Append(D(i.LineDiscountValue));
            // C4 P0-5: only appended when present so existing fingerprints are unchanged.
            if (i.OverrideUnitPrice.HasValue)
                sb.Append(",ovr=").Append(D(i.OverrideUnitPrice));
            // W2 slice 4a: only appended when present so existing fingerprints are unchanged.
            if (i.UnitId.HasValue)
                sb.Append(",unit=").Append(i.UnitId.Value.ToString("D")).Append(",eq=").Append(D(i.EnteredQuantity));
            // W2 slice 6b: only appended when present so existing fingerprints are unchanged.
            if (i.EstimateLineId.HasValue)
                sb.Append(",est=").Append(i.EstimateLineId.Value.ToString("D"));
            sb.Append('|');
        }
        foreach (var p in r.Payments)
        {
            sb.Append("pay=").Append((int)p.PaymentMode).Append(',')
              .Append(D(p.Amount)).Append(',')
              .Append(Q(p.ReferenceNumber?.Trim())).Append('|');
            sb.Append("cash_recv=").Append(D(p.CashReceived)).Append('|');
            sb.Append("cash_appl=").Append(D(p.CashApplied)).Append('|');
            sb.Append("change=").Append(D(p.ChangeGiven)).Append('|');
            sb.Append("operator=").Append(Q(p.Operator?.Trim())).Append('|');
            sb.Append("manual=").Append('1').Append('|');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
}
