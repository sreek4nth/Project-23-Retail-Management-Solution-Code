using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Application.Common.Billing;

/// <summary>
/// Pure validation logic for payment reconciliation. No database access, no MediatR -
/// used directly inside CompleteSale_Validator in Module 3.7, and also usable by the
/// frontend's mirrored TypeScript version for an instant UX check before submission.
/// The server-side check here is the one that's ever authoritative.
///
/// C3 DEC-04: extended with tender rules. Cash splits must have CashReceived >=
/// Amount (change is derived as CashReceived - Amount and must be non-negative).
/// Non-cash splits (UPI, Card) must have a ReferenceNumber and an Operator.
/// </summary>
public static class PaymentValidator
{
    /// <summary>
    /// Full tender information for a single payment split. The first three fields
    /// (PaymentMode, Amount, ReferenceNumber) predate C3; the rest were added for
    /// DEC-04 tender accounting.
    /// </summary>
    public record PaymentSplitInput(
        PaymentMode PaymentMode,
        decimal Amount,
        string? ReferenceNumber,
        decimal? CashReceived = null,
        decimal? CashApplied = null,
        decimal? ChangeGiven = null,
        string? Operator = null,
        bool IsManual = true);

    /// <summary>
    /// True if the sum of all payment splits matches the grand total, within a
    /// small tolerance (1 paisa) to absorb rounding noise from decimal math.
    /// NOTE: does NOT check tender rules - call GetReconciliationError for the
    /// full picture.
    /// </summary>
    public static bool IsReconciled(decimal grandTotal, List<PaymentSplitInput> splits, decimal tolerance = 0.01m)
    {
        var sum = splits.Sum(s => s.Amount);
        return Math.Abs(sum - grandTotal) <= tolerance;
    }

    /// <summary>
    /// Returns a human-readable reason the payment doesn't reconcile, or null if it does.
    /// Checks (in order):
    ///   1. At least one split.
    ///   2. Every split has positive amount.
    ///   3. Sum matches grand total within tolerance.
    ///   4. Cash splits: CashReceived >= Amount, ChangeGiven = CashReceived - Amount.
    ///   5. Non-cash splits: ReferenceNumber AND Operator are non-empty.
    /// </summary>
    public static string? GetReconciliationError(decimal grandTotal, List<PaymentSplitInput> splits)
    {
        if (splits.Count == 0)
            return "At least one payment is required.";

        if (splits.Any(s => s.Amount <= 0))
            return "Each payment split must be a positive amount.";

        var sum = splits.Sum(s => s.Amount);
        var diff = sum - grandTotal;

        if (diff > 0.01m)
            return $"Payment total ({sum:F2}) exceeds the grand total ({grandTotal:F2}) by {diff:F2}.";

        if (diff < -0.01m)
            return $"Payment total ({sum:F2}) is short of the grand total ({grandTotal:F2}) by {Math.Abs(diff):F2}.";

        // C3 DEC-04: tender rules per split
        for (var i = 0; i < splits.Count; i++)
        {
            var s = splits[i];
            var label = $"Payment split {i + 1} ({s.PaymentMode})";

            if (s.PaymentMode == PaymentMode.Cash)
            {
                if (!s.CashReceived.HasValue)
                    return $"{label}: Cash received is required for cash payments.";
                if (s.CashReceived.Value < s.Amount)
                    return $"{label}: Cash received ({s.CashReceived.Value:F2}) is less than the applied amount ({s.Amount:F2}).";
                // ChangeGiven, if provided, must equal CashReceived - Amount (validated to catch client bugs)
                if (s.ChangeGiven.HasValue)
                {
                    var expectedChange = s.CashReceived.Value - s.Amount;
                    if (Math.Abs(s.ChangeGiven.Value - expectedChange) > 0.01m)
                        return $"{label}: Change ({s.ChangeGiven.Value:F2}) does not match cash received minus applied ({expectedChange:F2}).";
                }
            }
            else if (s.PaymentMode == PaymentMode.StoreCredit)
            {
                // C4 Phase D: store-credit redemption requires a ledger debit that
                // does not yet exist. Refuse at validation until Phase D step 7 wires
                // IStoreCreditService.Redeem. See C4 ADR 004 Section 6.2.
                // Store credit: no tender fields required. Balance validation in IStoreCreditService.RedeemAsync.
            }
            else
            {
                // UPI or Card
                if (string.IsNullOrWhiteSpace(s.ReferenceNumber))
                    return $"{label}: Reference number is required for {s.PaymentMode} payments.";
                if (string.IsNullOrWhiteSpace(s.Operator))
                    return $"{label}: Operator (who verified the {s.PaymentMode} transaction) is required.";
            }
        }

        return null;
    }
    /// <summary>
    /// C4 Phase D: validates a credit sale's tenders. Same tender rules as
    /// GetReconciliationError (cash needs CashReceived, non-cash needs ReferenceNumber
    /// and Operator), but the sum must be LESS THAN the grand total (positive credit
    /// portion remains), not equal. Zero tenders is valid (a 100% credit sale).
    /// See C4 ADR 004 D3, D10.
    /// </summary>
    public static string? GetCreditSaleValidationError(decimal grandTotal, List<PaymentSplitInput> tenders)
    {
        if (grandTotal <= 0m)
            return "Credit sale requires a positive grand total.";

        var tendersSum = tenders.Sum(t => t.Amount);
        if (tendersSum >= grandTotal)
            return $"Credit sale tenders ({tendersSum:F2}) must be strictly less than the grand total ({grandTotal:F2}). Leave a positive credit portion, or set IsCreditSale = false.";

        for (var i = 0; i < tenders.Count; i++)
        {
            var t = tenders[i];
            var label = $"Tender split {i + 1} ({t.PaymentMode})";

            if (t.Amount <= 0m)
                return $"{label}: each tender must be a positive amount.";

            if (t.PaymentMode == PaymentMode.Cash)
            {
                if (!t.CashReceived.HasValue)
                    return $"{label}: Cash received is required for cash tenders.";
                if (t.CashReceived.Value < t.Amount)
                    return $"{label}: Cash received ({t.CashReceived.Value:F2}) is less than the applied amount ({t.Amount:F2}).";
            }
            else if (t.PaymentMode == PaymentMode.StoreCredit)
            {
                // Store credit: no tender fields required. Balance validation in IStoreCreditService.RedeemAsync.
            }
            else
            {
                if (string.IsNullOrWhiteSpace(t.ReferenceNumber))
                    return $"{label}: Reference number is required for {t.PaymentMode} tenders.";
                if (string.IsNullOrWhiteSpace(t.Operator))
                    return $"{label}: Operator (who verified the {t.PaymentMode} transaction) is required.";
            }
        }

        return null;
    }
}