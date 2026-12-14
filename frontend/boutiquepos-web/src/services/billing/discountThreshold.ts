// C3 DEC-06: discount policy.
// Cashier may apply discounts up to 10% effective. Anything above requires
// manager approval. This module is the single source of truth for the
// threshold check - all UI paths (line discount, invoice discount) go through
// requiresManagerApproval.
//
// Item 2 (C3 correction): the rule is expressed on EFFECTIVE discount, not on
// the raw percentage field. A fixed discount (e.g. Rs.500 off on Rs.1000 base)
// is 50% effective and must fire the gate exactly like a 50% percentage
// discount does. Callers must pass the pre-discount base amount so the
// effective percentage can be computed. Backend enforces the same rule.

import type { DiscountType } from '../../types/billing';

export const CASHIER_DISCOUNT_PCT_LIMIT = 10;

/**
 * Returns true if applying this discount requires manager approval.
 *
 * Rules:
 * - Percentage discounts above 10% require approval
 * - Fixed discounts are converted to an effective percentage against the
 *   base amount; anything above 10% requires approval
 * - Missing / non-finite / non-positive values never require approval
 * - A base amount of zero or below cannot yield a meaningful percentage;
 *   returns false (defensive - callers shouldn't reach here with an empty cart)
 */
export function requiresManagerApproval(
  discountType: DiscountType | undefined,
  discountValue: number | undefined,
  baseAmount: number | undefined
): boolean {
  if (discountType === undefined) return false;
  if (discountValue === undefined || discountValue === null) return false;
  if (!isFinite(discountValue)) return false;
  if (discountValue <= 0) return false;

  if (discountType === 'Percentage') {
    return discountValue > CASHIER_DISCOUNT_PCT_LIMIT;
  }

  if (discountType === 'Fixed') {
    if (baseAmount === undefined || baseAmount === null) return false;
    if (!isFinite(baseAmount)) return false;
    if (baseAmount <= 0) return false;
    const effectivePct = (discountValue / baseAmount) * 100;
    return effectivePct > CASHIER_DISCOUNT_PCT_LIMIT;
  }

  return false;
}

/**
 * Returns the effective discount percentage for a given discount, or null if
 * the inputs cannot produce a meaningful value. Used by approvalReason to give
 * the manager context, and by tests to assert computation.
 */
export function effectiveDiscountPct(
  discountType: DiscountType | undefined,
  discountValue: number | undefined,
  baseAmount: number | undefined
): number | null {
  if (discountType === undefined) return null;
  if (discountValue === undefined || discountValue === null) return null;
  if (!isFinite(discountValue) || discountValue <= 0) return null;

  if (discountType === 'Percentage') {
    return discountValue;
  }
  if (discountType === 'Fixed') {
    if (baseAmount === undefined || baseAmount === null) return null;
    if (!isFinite(baseAmount) || baseAmount <= 0) return null;
    return (discountValue / baseAmount) * 100;
  }
  return null;
}

/**
 * Returns a human-readable reason for the approval requirement.
 * Only meaningful when requiresManagerApproval returned true.
 *
 * Includes both the raw discount (for Fixed) and the effective percentage,
 * so the manager sees exactly what they are approving.
 */
export function approvalReason(
  discountType: DiscountType | undefined,
  discountValue: number,
  baseAmount: number | undefined
): string {
  const pct = effectiveDiscountPct(discountType, discountValue, baseAmount);
  const pctStr = pct === null ? '?' : pct.toFixed(2).replace(/\.?0+$/, '');
  if (discountType === 'Fixed') {
    return `Fixed discount of ${discountValue} (${pctStr}% of ${baseAmount ?? '?'}) exceeds the cashier limit of ${CASHIER_DISCOUNT_PCT_LIMIT}%. Manager approval required.`;
  }
  return `Percentage discount of ${discountValue}% exceeds the cashier limit of ${CASHIER_DISCOUNT_PCT_LIMIT}%. Manager approval required.`;
}