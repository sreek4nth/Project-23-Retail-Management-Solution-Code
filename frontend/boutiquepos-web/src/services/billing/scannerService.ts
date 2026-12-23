// C3 DEC-05: scanner fast-path logic.
// Extracted from POSBillingPage so it can be tested without DOM.
// Pure-ish: takes the search function and add-to-cart function as arguments,
// returns a ScanResult. No React, no window, no hidden state.

import type { ScanResult } from '../../components/billing/ScannerInput';

export type SearchFn = (barcode: string) => Promise<{ data: any[] }>;
// W5.1-0b (F-69): returns false when nothing was added (for example, all the stock is already in the cart).
export type AddToCartFn = (item: any) => boolean | void;

export async function scanToCart(
  barcode: string,
  search: SearchFn,
  addToCart: AddToCartFn
): Promise<ScanResult> {
  const trimmed = barcode.trim();
  if (!trimmed) {
    return { ok: false, message: 'Empty barcode' };
  }
  try {
    const res = await search(trimmed);
    const matches = res?.data ?? [];
    if (matches.length === 0) {
      return { ok: false, message: 'No product matches that barcode' };
    }
    // W2 slice 1 (GAP-W0-001): the lookup is exact; two items with the same code must not be guessed.
    if (matches.length > 1) {
      return { ok: false, message: 'More than one product has this code' };
    }
    const first = matches[0];
    if (first.quantityAvailable <= 0) {
      return { ok: false, message: 'Out of stock' };
    }
    // W5.1-0b (F-69): no "Added" when the cart did not change.
    if (addToCart(first) === false) {
      return { ok: false, message: 'Not added: all the stock is already in the bill' };
    }
    return { ok: true };
  } catch {
    return { ok: false, message: 'Lookup failed' };
  }
}