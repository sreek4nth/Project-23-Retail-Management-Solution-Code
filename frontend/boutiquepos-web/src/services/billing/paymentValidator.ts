import type { PaymentSplitEntry } from '../../types/billing';

/**
 * C3 DEC-04: reconciliation + tender rules.
 * Mirrors the backend PaymentValidator.GetReconciliationError exactly.
 *
 * Checks, in order:
 *   1. At least one split.
 *   2. Every split has a positive amount.
 *   3. Sum matches grand total within tolerance (0.01).
 *   4. Cash splits: cashReceived >= amount; changeGiven = cashReceived - amount.
 *   5. Non-cash splits: referenceNumber AND operator are non-empty.
 *
 * Returns null if fully valid, otherwise a human-readable reason.
 */
export function getReconciliationError(grandTotal: number, splits: PaymentSplitEntry[]): string | null {
  if (splits.length === 0) return 'At least one payment is required.';
  if (splits.some((s) => s.amount <= 0)) return 'Each payment split must be a positive amount.';

  const sum = splits.reduce((acc, s) => acc + s.amount, 0);
  const diff = sum - grandTotal;

  if (diff > 0.01) {
    return `Payment total (₹${sum.toFixed(2)}) exceeds the grand total (₹${grandTotal.toFixed(2)}) by ₹${diff.toFixed(2)}.`;
  }
  if (diff < -0.01) {
    return `Payment total (₹${sum.toFixed(2)}) is short of the grand total (₹${grandTotal.toFixed(2)}) by ₹${Math.abs(diff).toFixed(2)}.`;
  }

  // C3 DEC-04: tender rules per split
  for (let i = 0; i < splits.length; i++) {
    const s = splits[i];
    const label = `Payment split ${i + 1} (${s.paymentMode})`;

    if (s.paymentMode === 'Cash') {
      if (s.cashReceived == null) {
        return `${label}: Cash received is required for cash payments.`;
      }
      if (s.cashReceived < s.amount) {
        return `${label}: Cash received (₹${s.cashReceived.toFixed(2)}) is less than the applied amount (₹${s.amount.toFixed(2)}).`;
      }
      if (s.changeGiven != null) {
        const expectedChange = Math.round((s.cashReceived - s.amount) * 100) / 100;
        if (Math.abs(s.changeGiven - expectedChange) > 0.01) {
          return `${label}: Change (₹${s.changeGiven.toFixed(2)}) does not match cash received minus applied (₹${expectedChange.toFixed(2)}).`;
        }
      }
    } else {
      if (!s.referenceNumber || s.referenceNumber.trim() === '') {
        return `${label}: Reference number is required for ${s.paymentMode} payments.`;
      }
      if (!s.operator || s.operator.trim() === '') {
        return `${label}: Operator (who verified the ${s.paymentMode} transaction) is required.`;
      }
    }
  }

  return null;
}

export function isReconciled(grandTotal: number, splits: PaymentSplitEntry[]): boolean {
  return getReconciliationError(grandTotal, splits) === null;
}

/**
 * C4 final run, G-02: credit-sale tender rules. Mirrors the backend
 * PaymentValidator.GetCreditSaleValidationError: tenders may be empty (wholly on
 * credit), each tender must be positive and valid, and tenders must be strictly
 * less than the grand total so a positive amount is left on credit. Limit and
 * customer checks are separate (the page checks them; the server is authoritative).
 */
export function getCreditSaleError(grandTotal: number, splits: PaymentSplitEntry[]): string | null {
  if (grandTotal <= 0) return 'Credit sale requires a positive grand total.';
  if (splits.some((s) => s.amount <= 0)) return 'Each payment split must be a positive amount.';
  const sum = splits.reduce((acc, s) => acc + s.amount, 0);
  if (sum >= grandTotal - 0.005) {
    return `Payments (₹${sum.toFixed(2)}) cover the whole bill - nothing is left on credit. Untick "Sell on credit" or reduce the payment.`;
  }
  // Tender field rules: reuse the normal check against the tendered sum.
  return splits.length === 0 ? null : getReconciliationError(sum, splits);
}
