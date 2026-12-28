// C3 DEC-05: scanner fast-path logic.
// Extracted from POSBillingPage so it can be tested without DOM.
// Pure-ish: takes the search function and add-to-cart function as arguments,
// returns a ScanResult. No React, no window, no hidden state.

import type { ScanResult } from '../../components/billing/ScannerInput';

export type SearchFn = (barcode: string) => Promise<{ data: any[] }>;
// W5.1-0b (F-69): returns false when nothing was added (for example, all the stock is already in the cart).
// W7-4: or a message saying why the scan was not added.
export type AddToCartFn = (item: any) => boolean | string | void;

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
    // W7-4 (GAP-W7-003): a barcode of a pack (for example 1 BOX = 12 PCS) needs a whole pack in stock.
    if (first.scannedUnitId && first.scannedUnitFactor && first.scannedUnitFactor > first.quantityAvailable) {
      return { ok: false, message: `Out of stock for 1 ${first.scannedUnitCode ?? 'pack'}` };
    }
    // W5.1-0b (F-69): no "Added" when the cart did not change.
    const added = addToCart(first);
    if (typeof added === 'string') {
      return { ok: false, message: added };
    }
    if (added === false) {
      return { ok: false, message: 'Not added: all the stock is already in the bill' };
    }
    return { ok: true };
  } catch {
    return { ok: false, message: 'Lookup failed' };
  }
}
// W7-4 (GAP-W7-003): the unit one scan adds (null = 1 base unit) and why a scan cannot go on the line already in
// the bill. A scan never mixes units on one line: a pack barcode of an item billed in another unit (or the item's
// own code while its line is in a pack unit) is refused with the unit the line is in. Estimate lines keep their own
// rule (they do not grow).
export interface ScanUnit { unitId: string; code: string; factor: number }

export function scanUnitOf(item: { scannedUnitId?: string | null; scannedUnitCode?: string | null; scannedUnitFactor?: number | null }): ScanUnit | null {
  return item.scannedUnitId && item.scannedUnitFactor
    ? { unitId: item.scannedUnitId, code: item.scannedUnitCode ?? '', factor: item.scannedUnitFactor }
    : null;
}

export function scanUnitRefusal(
  line: { unitId?: string; unitCode?: string; estimateLineId?: string } | undefined,
  sku: string,
  scanUnit: ScanUnit | null,
): string | null {
  if (!line || line.estimateLineId) return null;
  if ((line.unitId ?? null) === (scanUnit?.unitId ?? null)) return null;
  return `Not added: ${sku} is already in the bill in ${line.unitCode ?? 'its base unit'}; this code is for ${scanUnit ? `1 ${scanUnit.code}` : '1 base unit'}. Change the quantity on that line.`;
}
