// C3 DEC-06 + Item 2 correction: discount threshold unit tests.
// The per-component check now includes fixed-amount discounts converted to
// effective percentage against the base amount. The combined (line + invoice)
// rule is enforced by the backend and by POSBillingPage.checkDiscountThreshold.

import { describe, it, expect } from 'vitest';
import { requiresManagerApproval, approvalReason, CASHIER_DISCOUNT_PCT_LIMIT } from './discountThreshold';

describe('requiresManagerApproval — per-component', () => {
  it('returns false for undefined type', () => {
    expect(requiresManagerApproval(undefined, 25, 100)).toBe(false);
  });

  it('returns false for percentage discounts at or below 10%', () => {
    expect(requiresManagerApproval('Percentage', 0, 100)).toBe(false);
    expect(requiresManagerApproval('Percentage', 5, 100)).toBe(false);
    expect(requiresManagerApproval('Percentage', 10, 100)).toBe(false);
    expect(requiresManagerApproval('Percentage', CASHIER_DISCOUNT_PCT_LIMIT, 100)).toBe(false);
  });

  it('returns true for percentage discounts above 10%', () => {
    expect(requiresManagerApproval('Percentage', 10.01, 100)).toBe(true);
    expect(requiresManagerApproval('Percentage', 50, 100)).toBe(true);
    expect(requiresManagerApproval('Percentage', 100, 100)).toBe(true);
  });

  it('returns false for fixed discounts of 10% or below of base', () => {
    expect(requiresManagerApproval('Fixed', 0, 100)).toBe(false);
    expect(requiresManagerApproval('Fixed', 10, 100)).toBe(false);
    expect(requiresManagerApproval('Fixed', 100, 1000)).toBe(false);
  });

  it('returns true for fixed discounts above 10% of base — closes the bypass', () => {
    expect(requiresManagerApproval('Fixed', 10.01, 100)).toBe(true);
    expect(requiresManagerApproval('Fixed', 11, 100)).toBe(true);
    expect(requiresManagerApproval('Fixed', 500, 1000)).toBe(true);
    expect(requiresManagerApproval('Fixed', 100000, 100000)).toBe(true);
  });

  it('returns false when base is zero, negative, or non-finite', () => {
    expect(requiresManagerApproval('Fixed', 500, 0)).toBe(false);
    expect(requiresManagerApproval('Fixed', 500, -100)).toBe(false);
    expect(requiresManagerApproval('Fixed', 500, NaN)).toBe(false);
    expect(requiresManagerApproval('Fixed', 500, Infinity)).toBe(false);
    expect(requiresManagerApproval('Fixed', 500, undefined)).toBe(false);
  });

  it('returns false for non-finite or negative discount values', () => {
    expect(requiresManagerApproval('Percentage', undefined, 100)).toBe(false);
    expect(requiresManagerApproval('Percentage', NaN, 100)).toBe(false);
    expect(requiresManagerApproval('Percentage', Infinity, 100)).toBe(false);
    expect(requiresManagerApproval('Percentage', -5, 100)).toBe(false);
    expect(requiresManagerApproval('Fixed', -100, 100)).toBe(false);
  });
});

describe('approvalReason', () => {
  it('percentage: mentions the value and the limit', () => {
    const reason = approvalReason('Percentage', 15, 100);
    expect(reason).toContain('15%');
    expect(reason).toContain('10%');
    expect(reason.toLowerCase()).toContain('manager');
  });

  it('fixed: mentions the raw amount, the effective percent, and the limit', () => {
    const reason = approvalReason('Fixed', 500, 1000);
    expect(reason).toContain('500');
    expect(reason).toContain('50%');
    expect(reason).toContain('10%');
    expect(reason.toLowerCase()).toContain('manager');
  });
});