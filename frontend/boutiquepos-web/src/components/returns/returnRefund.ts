import type { ReturnableItem, ReturnQuote } from '../../types/returns';
// C4: refund for a selected quantity. Exact server quote when available; otherwise a
// proportional share of the server-computed remaining refundable value of the line
// (discounts and GST as charged) - never quantity x list unit price.
export function lineRefund(item: ReturnableItem, qty: number, quote?: ReturnQuote | null): number {
  const q = quote?.lines.find(l => l.saleItemId === item.saleItemId && l.returnQuantity === qty);
  if (q) return q.refundAmount;
  if (qty <= 0 || item.returnableQuantity <= 0) return 0;
  return Math.round((item.maxRefundableAmount * qty / item.returnableQuantity) * 100) / 100;
}
