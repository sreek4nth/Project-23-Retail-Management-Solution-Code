// src/services/purchaseReturns/purchaseReturnValidator.ts
// C4 final run, G-04 — client-side mirror of the backend rules, so the screen
// explains a problem before posting. The backend remains the authority.

import type { PurchaseReturnEligibleLine } from '../../types/purchaseReturn';

export interface ReturnFormState {
  quantities: Record<string, string>; // goodsReceiptLineItemId -> typed quantity
  reason: string;
  managerEmail: string;
  pin: string;
}

export function getPurchaseReturnError(
  lines: PurchaseReturnEligibleLine[],
  form: ReturnFormState
): string | null {
  let any = false;
  for (const line of lines) {
    const raw = (form.quantities[line.goodsReceiptLineItemId] ?? '').trim();
    if (raw === '') continue;
    const qty = Number(raw);
    if (!Number.isFinite(qty) || qty < 0) return `${line.sku}: enter a valid quantity.`;
    if (qty === 0) continue;
    if (Math.round(qty * 1000) !== qty * 1000) return `${line.sku}: at most 3 decimal places.`;
    if (qty > line.eligibleQuantity)
      return `${line.sku}: only ${line.eligibleQuantity} can still be returned.`;
    if (qty > line.quantityOnHand)
      return `${line.sku}: only ${line.quantityOnHand} in stock.`;
    any = true;
  }
  if (!any) return 'Enter a quantity to return on at least one line.';
  if (!form.reason.trim()) return 'Reason is required.';
  if (!form.managerEmail.trim() || !form.pin.trim()) return 'Manager email and PIN are required to approve.';
  return null;
}
