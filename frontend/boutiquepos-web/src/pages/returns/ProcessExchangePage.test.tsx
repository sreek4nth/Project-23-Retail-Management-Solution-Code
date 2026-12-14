// A03 GST-reconciliation fix (2026-12-03): regression tests for the exchange
// replacement-pricing bug.
//
// Reported bug: return credit ₹418.95 (GST-inclusive), replacement
// WALK-KURTHI-M priced at ₹1,500 before tax at 12% GST. The backend
// correctly prices the replacement at a GST-inclusive ₹1,680 (customer owes
// ₹1,261.05), but the page used to compute a pre-tax-only replacementEstimate
// of ₹1,500, producing a difference of ₹1,081.05. When the cashier corrected
// the tendered amount to the real ₹1,261.05, getReconciliationError flagged
// it as "overpaid by ₹180" because the page's own difference was still wrong.
//
// Fix: computeExchangeTotals() (extracted from ProcessExchangePage, see that
// file) now prices the replacement via calculateSale() — the same
// GST-inclusive pipeline that mirrors the backend SaleCalculator — so
// replacementEstimate and difference are correct, and everything downstream
// (the auto-filled payment split, getReconciliationError) is too.
//
// Pure logic tests, no DOM - matches the existing suite convention
// (see paymentValidator.test.ts, saleCalculator.test.ts) and this project's
// established no-RTL / extracted-logic pattern (scannerService.scanToCart).

import { describe, it, expect } from 'vitest';
import { computeExchangeTotals, type ReplacementLineInput } from './ProcessExchangePage';
import { getReconciliationError } from '../../services/billing/paymentValidator';
import type { PaymentSplitEntry } from '../../types/billing';

// Mirrors the auto-fill effect in ProcessExchangePage: when difference > 0.01,
// a single full-amount Cash split is created automatically.
function autoFilledCashSplit(amount: number): PaymentSplitEntry {
  return {
    id: 'auto-1',
    paymentMode: 'Cash',
    amount,
    cashReceived: amount,
    cashApplied: amount,
    changeGiven: 0,
  };
}

describe('computeExchangeTotals - A03 reported scenario (GST-exclusive replacement)', () => {
  const walkthroughKurthi: ReplacementLineInput = {
    productVariantId: 'pv-walk-kurthi-m',
    sellingPrice: 1500,
    gstRate: 12,
    isTaxInclusive: false,
  };

  it('prices the replacement GST-inclusive at ₹1,680.00, not the pre-tax ₹1,500.00', () => {
    const { replacementEstimate } = computeExchangeTotals(walkthroughKurthi, 1, 418.95);
    expect(replacementEstimate).toBe(1680);
  });

  it('computes the difference as ₹1,261.05, matching the backend customerOwes — not the previously-reported ₹1,081.05', () => {
    const { difference } = computeExchangeTotals(walkthroughKurthi, 1, 418.95);
    expect(difference).toBe(1261.05);
  });

  it('auto-filling the payment split with the corrected difference reconciles cleanly (no more false "overpaid by ₹180")', () => {
    const { difference } = computeExchangeTotals(walkthroughKurthi, 1, 418.95);
    const splits = [autoFilledCashSplit(difference)];

    expect(getReconciliationError(difference, splits)).toBeNull();
  });

  it('the old pre-tax estimate would have under-collected and been correctly rejected as short, demonstrating the bug was real', () => {
    const oldPreTaxEstimate = 1 * walkthroughKurthi.sellingPrice; // 1500.00
    const oldDifference = Math.round((oldPreTaxEstimate - 418.95) * 100) / 100; // 1081.05
    const splitsAtOldAmount = [autoFilledCashSplit(oldDifference)];

    // Validating against the CORRECT grand total (1680 - 418.95 = 1261.05) with the
    // OLD (wrong) payment amount reproduces the originally-reported mismatch.
    const correctDifference = 1261.05;
    expect(getReconciliationError(correctDifference, splitsAtOldAmount)).toMatch(/short/i);
  });
});

describe('computeExchangeTotals - GST-inclusive replacement', () => {
  it('does not double-tax a replacement whose price already includes GST', () => {
    const inclusiveVariant: ReplacementLineInput = {
      productVariantId: 'pv-2',
      sellingPrice: 1680, // already GST-inclusive
      gstRate: 12,
      isTaxInclusive: true,
    };
    const { replacementEstimate, difference } = computeExchangeTotals(inclusiveVariant, 1, 418.95);

    expect(replacementEstimate).toBe(1680);
    expect(difference).toBe(1261.05);
  });
});

describe('computeExchangeTotals - zero-GST replacement', () => {
  it('charges no GST when the replacement variant has gstRate 0', () => {
    const zeroGstVariant: ReplacementLineInput = {
      productVariantId: 'pv-3',
      sellingPrice: 1500,
      gstRate: 0,
      isTaxInclusive: false,
    };
    const { replacementEstimate, difference } = computeExchangeTotals(zeroGstVariant, 1, 418.95);

    expect(replacementEstimate).toBe(1500);
    expect(difference).toBe(1081.05);
  });
});

describe('computeExchangeTotals - no replacement selected', () => {
  it('returns a zero estimate and a negative difference equal to -returnValue', () => {
    const { replacementEstimate, difference } = computeExchangeTotals(null, 1, 418.95);

    expect(replacementEstimate).toBe(0);
    expect(difference).toBe(-418.95);
  });
});
