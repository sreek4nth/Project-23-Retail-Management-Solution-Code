// C3 DEC-04: payment reconciliation + tender rules.
// Pure logic tests, no DOM - matches the existing suite convention.

import { describe, it, expect } from 'vitest';
import { getReconciliationError, isReconciled } from './paymentValidator';
import type { PaymentSplitEntry } from '../../types/billing';

function cash(id: string, amount: number, cashReceived?: number, changeGiven?: number): PaymentSplitEntry {
  return { id, paymentMode: 'Cash', amount, cashReceived, changeGiven };
}

function upi(id: string, amount: number, referenceNumber?: string, operator?: string): PaymentSplitEntry {
  return { id, paymentMode: 'UPI', amount, referenceNumber, operator };
}

function card(id: string, amount: number, referenceNumber?: string, operator?: string): PaymentSplitEntry {
  return { id, paymentMode: 'Card', amount, referenceNumber, operator };
}

describe('getReconciliationError - sum checks', () => {
  it('rejects empty splits', () => {
    expect(getReconciliationError(100, [])).toMatch(/at least one payment/i);
  });

  it('rejects non-positive amounts', () => {
    expect(getReconciliationError(100, [cash('1', 0, 0)])).toMatch(/positive amount/i);
    expect(getReconciliationError(100, [cash('1', -5, 0)])).toMatch(/positive amount/i);
  });

  it('rejects when sum exceeds grand total', () => {
    const err = getReconciliationError(100, [cash('1', 150, 150)]);
    expect(err).toMatch(/exceeds/i);
  });

  it('rejects when sum is short of grand total', () => {
    const err = getReconciliationError(100, [cash('1', 50, 50)]);
    expect(err).toMatch(/short of/i);
  });

  it('accepts when sum matches within tolerance', () => {
    expect(getReconciliationError(100, [cash('1', 100, 100)])).toBeNull();
  });
});

describe('getReconciliationError - cash tender', () => {
  it('requires cashReceived for cash', () => {
    const err = getReconciliationError(100, [{ id: '1', paymentMode: 'Cash', amount: 100 }]);
    expect(err).toMatch(/cash received is required/i);
  });

  it('rejects cashReceived less than amount', () => {
    const err = getReconciliationError(100, [cash('1', 100, 80)]);
    expect(err).toMatch(/cash received.*less than/i);
  });

  it('accepts cashReceived equal to amount (no change)', () => {
    expect(getReconciliationError(100, [cash('1', 100, 100, 0)])).toBeNull();
  });

  it('accepts cashReceived greater than amount (with change)', () => {
    expect(getReconciliationError(100, [cash('1', 100, 150, 50)])).toBeNull();
  });

  it('rejects inconsistent changeGiven', () => {
    // 100 applied, 150 received, but changeGiven claims 20 (should be 50)
    const err = getReconciliationError(100, [cash('1', 100, 150, 20)]);
    expect(err).toMatch(/change.*does not match/i);
  });
});

describe('getReconciliationError - UPI and Card', () => {
  it('requires referenceNumber for UPI', () => {
    const err = getReconciliationError(100, [upi('1', 100, undefined, 'Alice')]);
    expect(err).toMatch(/reference number is required/i);
  });

  it('requires operator for UPI', () => {
    const err = getReconciliationError(100, [upi('1', 100, 'TXN-1', undefined)]);
    expect(err).toMatch(/operator.*required/i);
  });

  it('rejects whitespace-only reference or operator', () => {
    expect(getReconciliationError(100, [upi('1', 100, '  ', 'Alice')])).toMatch(/reference number/i);
    expect(getReconciliationError(100, [upi('1', 100, 'TXN-1', '  ')])).toMatch(/operator/i);
  });

  it('accepts UPI with reference and operator', () => {
    expect(getReconciliationError(100, [upi('1', 100, 'TXN-1', 'Alice')])).toBeNull();
  });

  it('accepts Card with reference and operator', () => {
    expect(getReconciliationError(100, [card('1', 100, 'AUTH-1', 'Bob')])).toBeNull();
  });
});

describe('getReconciliationError - mixed splits', () => {
  it('accepts cash + UPI split when both valid', () => {
    const splits = [cash('1', 60, 60), upi('2', 40, 'TXN-2', 'Carol')];
    expect(getReconciliationError(100, splits)).toBeNull();
  });

  it('rejects mixed split when only the UPI half is invalid', () => {
    const splits = [cash('1', 60, 60), upi('2', 40, undefined, 'Carol')];
    const err = getReconciliationError(100, splits);
    expect(err).toMatch(/reference number/i);
  });
});

describe('isReconciled', () => {
  it('returns true for fully valid single cash split', () => {
    expect(isReconciled(100, [cash('1', 100, 100)])).toBe(true);
  });

  it('returns false when tender rules fail', () => {
    expect(isReconciled(100, [cash('1', 100)])).toBe(false);
  });
});