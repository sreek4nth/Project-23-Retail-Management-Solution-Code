using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Application.Common.Billing;

/// <summary>
/// C4 DEC-06: canonical hash of the financial payload a manager approved.
/// Both issuance and consumption compute this hash. Any change to items,
/// quantities, discounts, or acknowledged grand total produces a different hash,
/// invalidating the token.
///
/// C4 ADR 003 section 6: the hash input is purpose-prefixed ("SaleDiscount|v1|..."),
/// so a token for one purpose cannot be replayed as another even if the payload
/// bytes happen to collide.
///
/// Each ApprovalPurpose has its own canonical form via a dedicated method.
/// Do not add a catch-all generic method - the caller must know which payload
/// shape it is hashing, and the compiler should enforce it.
///
/// Canonicalization rules (v1):
///   - Sale-discount payload: items sorted by ProductVariantId ascending;
///     decimal F3 (numeric(18,3)) invariant; null discounts render as 'none'/0.000.
///   - Bill-discrepancy payload: single line, mq/bq at F3, mc/bc at F4
///     (numeric(18,4)) invariant.
///   - Purpose prefix first, then version prefix 'v1|'.
/// </summary>
public static class ApprovalPayloadHasher
{
    // C4 P0-5: OverrideUnitPrice is the manager-approved manual selling price for
    // the line (DEC-06 #2). It is appended to the line's canonical form only when
    // present, so every existing v1 hash (no override) is byte-for-byte unchanged.
    public record LineInput(
        Guid ProductVariantId,
        decimal Quantity,
        DiscountType? LineDiscountType,
        decimal? LineDiscountValue,
        decimal? OverrideUnitPrice = null);

    public static string ComputeHash(
        ApprovalPurpose purpose,
        IEnumerable<LineInput> lines,
        DiscountType? invoiceDiscountType,
        decimal? invoiceDiscountValue,
        decimal acknowledgedGrandTotal)
    {
        var sb = new StringBuilder();
        sb.Append(purpose.ToString())
          .Append('|')
          .Append("v1|");

        var sorted = lines
            .OrderBy(l => l.ProductVariantId)
            .ToList();

        foreach (var line in sorted)
        {
            sb.Append("item|")
              .Append(line.ProductVariantId.ToString("D"))
              .Append('|')
              .Append(Fmt(line.Quantity))
              .Append('|')
              .Append(line.LineDiscountType?.ToString() ?? "none")
              .Append('|')
              .Append(Fmt(line.LineDiscountValue));
            if (line.OverrideUnitPrice.HasValue)
                sb.Append("|ovr|").Append(Fmt(line.OverrideUnitPrice));
            sb.Append(';');
        }

        sb.Append("inv|")
          .Append(invoiceDiscountType?.ToString() ?? "none")
          .Append('|')
          .Append(Fmt(invoiceDiscountValue))
          .Append('|')
          .Append(Fmt(acknowledgedGrandTotal));

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    /// <summary>
    /// Bill-discrepancy payload hash. Canonical form:
    ///   "BillDiscrepancy|v1|line={id}|mq={matchedQty}|mc={matchedCost}|bq={billedQty}|bc={billedCost}"
    /// Purpose-prefixed per ADR 003 section 6, so a SaleDiscount token cannot be
    /// replayed as a BillDiscrepancy token even if payload bytes happen to collide.
    /// Quantities at F3 (numeric(18,3)), unit costs at F4 (numeric(18,4)) per DEC-09.
    /// The variance is derived (matched minus billed) and is intentionally not part
    /// of the hash - editing either side invalidates the token.
    /// </summary>
    public static string ComputeBillDiscrepancyHash(
        Guid supplierBillLineItemId,
        decimal matchedQuantity,
        decimal matchedUnitCost,
        decimal billedQuantity,
        decimal billedUnitCost)
    {
        var sb = new StringBuilder();
        sb.Append(ApprovalPurpose.BillDiscrepancy.ToString())
          .Append('|')
          .Append("v1|")
          .Append("line=").Append(supplierBillLineItemId.ToString("D"))
          .Append("|mq=").Append(FmtQty(matchedQuantity))
          .Append("|mc=").Append(FmtCost(matchedUnitCost))
          .Append("|bq=").Append(FmtQty(billedQuantity))
          .Append("|bc=").Append(FmtCost(billedUnitCost));

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    /// <summary>
    /// Credit-limit-change payload hash. Canonical form:
    ///   "CreditLimitChange|v1|approval={id}|req={requestedAmount}|app={approvedAmount}"
    /// Purpose-prefixed per ADR 003 section 6, so a token for another purpose cannot
    /// be replayed. Amounts at F2 (numeric(18,2)). Editing either amount or swapping
    /// the target approval row invalidates the token.
    /// </summary>
    public static string ComputeCreditLimitChangeHash(
        Guid creditLimitApprovalId,
        decimal requestedAmount,
        decimal approvedAmount)
    {
        var sb = new StringBuilder();
        sb.Append(ApprovalPurpose.CreditLimitChange.ToString())
          .Append('|')
          .Append("v1|")
          .Append("approval=").Append(creditLimitApprovalId.ToString("D"))
          .Append("|req=").Append(requestedAmount.ToString("F2", CultureInfo.InvariantCulture))
          .Append("|app=").Append(approvedAmount.ToString("F2", CultureInfo.InvariantCulture));

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    /// <summary>
    /// C4 P0-5 (DEC-06 #7) sale-void payload hash. Canonical form:
    ///   "Void|v1|sale={saleId}|total={grandTotal F2}|reason={trimmed reason}"
    /// Binds the manager's approval to this sale, its total and the stated reason;
    /// a token for another sale, or with an edited reason, does not verify.
    /// </summary>
    public static string ComputeSaleVoidHash(Guid saleId, decimal grandTotal, string reason)
    {
        var s = $"{ApprovalPurpose.Void}|v1|sale={saleId:D}|total={grandTotal.ToString("F2", CultureInfo.InvariantCulture)}|reason={reason.Trim()}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
    }

    private static string Fmt(decimal? value)
        => (value ?? 0m).ToString("F3", CultureInfo.InvariantCulture);

    private static string FmtQty(decimal value)
        => value.ToString("F3", CultureInfo.InvariantCulture);

    private static string FmtCost(decimal value)
        => value.ToString("F4", CultureInfo.InvariantCulture);
    /// <summary>
    /// Collection-reversal payload hash. Canonical form:
    ///   "CollectionReversal|v1|collection={id}|amount={amount}"
    /// Amounts at F2. Editing the collection amount or swapping the target
    /// collection invalidates the token. See C4 ADR 004 D8.
    /// </summary>
    /// <summary>
    /// C4 final run, G-01: binds a Purpose=Reversal token to one customer opening-due
    /// ledger row and its amount (reversal of an opening receivable).
    /// </summary>
    public static string ComputeOpeningBalanceReversalHash(Guid customerLedgerId, decimal amount)
    {
        var sb = new StringBuilder();
        sb.Append(ApprovalPurpose.Reversal.ToString())
          .Append('|')
          .Append("v1|")
          .Append("opening-balance=").Append(customerLedgerId.ToString("D"))
          .Append("|amount=").Append(amount.ToString("F2", CultureInfo.InvariantCulture));
        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    public static string ComputeCollectionReversalHash(
        Guid customerCollectionId,
        decimal amount)
    {
        var sb = new StringBuilder();
        sb.Append(ApprovalPurpose.CollectionReversal.ToString())
          .Append('|')
          .Append("v1|")
          .Append("collection=").Append(customerCollectionId.ToString("D"))
          .Append("|amount=").Append(amount.ToString("F2", CultureInfo.InvariantCulture));

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }
    /// <summary>
    /// Cash-variance-exception payload hash for CloseShift. Canonical form:
    ///   "CashVarianceException|v1|shift={id}|exp={F2}|cnt={F2}|var={F2}|reason={reason}"
    /// Purpose-prefixed per ADR 003 section 6. Amounts at F2 (numeric(18,2)).
    /// Editing any of expected/counted/variance, swapping the shift, or changing
    /// the variance reason invalidates the token. Null/blank reason renders "none".
    /// See ADR 005 D6.
    /// </summary>
    public static string ComputeCashVarianceHash(
        Guid shiftId,
        decimal expectedCash,
        decimal countedCash,
        decimal variance,
        string? varianceReason)
    {
        var sb = new StringBuilder();
        sb.Append(ApprovalPurpose.CashVarianceException.ToString())
          .Append('|')
          .Append("v1|")
          .Append("shift=").Append(shiftId.ToString("D"))
          .Append("|exp=").Append(expectedCash.ToString("F2", CultureInfo.InvariantCulture))
          .Append("|cnt=").Append(countedCash.ToString("F2", CultureInfo.InvariantCulture))
          .Append("|var=").Append(variance.ToString("F2", CultureInfo.InvariantCulture))
          .Append("|reason=").Append(string.IsNullOrWhiteSpace(varianceReason) ? "none" : varianceReason.Trim());

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }
    /// <summary>
    /// Shift-reopen payload hash. Canonical form:
    ///   "ShiftReopen|v1|shift={id}|reason={reason}"
    /// Purpose-prefixed per ADR 003 section 6. Editing the reason or swapping the
    /// shift invalidates the token. Blank reason renders "none". See ADR 005 D7.
    /// </summary>
    public static string ComputeShiftReopenHash(Guid shiftId, string? reason)
    {
        var sb = new StringBuilder();
        sb.Append(ApprovalPurpose.ShiftReopen.ToString())
          .Append('|')
          .Append("v1|")
          .Append("shift=").Append(shiftId.ToString("D"))
          .Append("|reason=").Append(string.IsNullOrWhiteSpace(reason) ? "none" : reason.Trim());

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    /// <summary>
    /// C4 P0-5 return-limit payload hash. Canonical form:
    ///   "ReturnLimitException|v1|sale={id}|item={saleItemId}|{qty F3};...|refund={F2}"
    /// Lines are consolidated by SaleItemId and sorted ascending, so the hash binds the
    /// manager's approval to exactly the sale, lines, quantities and server-computed
    /// refund total. Any change (extra unit, different line, different amount) produces
    /// a different hash and the token is rejected.
    /// </summary>
    /// <summary>
    /// W4 slice 7 (CTL-07, CTL-09; check W4-06): over-limit credit approval. Canonical form:
    ///   "CreditLimitException|v1|customer={id}|credit={F2}|exposure={F2}|limit={F2}"
    /// Binds the approval to this customer, this credit amount, the customer's balance after the sale and the
    /// limit at approval; any change (another sale, a collection, a new limit) needs a new approval.
    /// </summary>
    public static string ComputeCreditLimitExceptionHash(Guid customerId, decimal creditAmount, decimal projectedExposure, decimal limit)
    {
        var text = $"{ApprovalPurpose.CreditLimitException}|v1|customer={customerId:D}" +
                   $"|credit={creditAmount.ToString("F2", CultureInfo.InvariantCulture)}" +
                   $"|exposure={projectedExposure.ToString("F2", CultureInfo.InvariantCulture)}" +
                   $"|limit={limit.ToString("F2", CultureInfo.InvariantCulture)}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    }

    public static string ComputeReturnLimitHash(
        Guid originalSaleId,
        IEnumerable<(Guid SaleItemId, decimal Quantity)> lines,
        decimal refundTotal)
    {
        var sb = new StringBuilder();
        sb.Append(ApprovalPurpose.ReturnLimitException.ToString())
          .Append('|')
          .Append("v1|")
          .Append("sale=").Append(originalSaleId.ToString("D"));

        foreach (var line in lines
                     .GroupBy(l => l.SaleItemId)
                     .Select(g => (SaleItemId: g.Key, Quantity: g.Sum(x => x.Quantity)))
                     .OrderBy(l => l.SaleItemId))
        {
            sb.Append("|item=").Append(line.SaleItemId.ToString("D"))
              .Append('|').Append(FmtQty(line.Quantity)).Append(';');
        }

        sb.Append("|refund=").Append(refundTotal.ToString("F2", CultureInfo.InvariantCulture));

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    /// <summary>
    /// Damaged-stock disposition payload hash. Canonical form:
    ///   "{Purpose}|v1|variant={id}|qty={F3}|from={From}|to={To}|reason={trimmed}"
    /// Purpose is DamagedStockReinstatement when To == Sellable, else
    /// DamagedStockWriteOff - the same rule DisposeStock_Handler uses to pick the
    /// expected purpose, so the hash and the purpose check are always consistent.
    /// Binds the manager's approval to exactly this variant, quantity, direction
    /// and reason; any change produces a different hash and the token is refused.
    /// </summary>
    public static string ComputeDamagedStockHash(
        Guid productVariantId,
        decimal quantity,
        string from,
        string to,
        string reason)
    {
        var purpose = to == "Sellable"
            ? ApprovalPurpose.DamagedStockReinstatement
            : ApprovalPurpose.DamagedStockWriteOff;

        var sb = new StringBuilder();
        sb.Append(purpose.ToString())
          .Append("|v1|variant=").Append(productVariantId.ToString("D"))
          .Append("|qty=").Append(quantity.ToString("F3", CultureInfo.InvariantCulture))
          .Append("|from=").Append(from)
          .Append("|to=").Append(to)
          .Append("|reason=").Append(string.IsNullOrWhiteSpace(reason) ? "none" : reason.Trim());

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }
}