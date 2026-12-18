// C4 P0-5 (DEC-06 #2): manual selling-price override on a cart line.
// The price the line is sold at is the override when set, else the catalogue
// SellingPrice. Any override needs manager approval; the server binds the
// approval token to each overridden line's price.
import type { CartItem } from '../../types/billing';

// W1 slice 7c: the line's list price is the chosen selling rate, else the catalogue SellingPrice.
export function listUnitPrice(item: Pick<CartItem, 'sellingPrice' | 'rateUnitPrice'>): number {
  return item.rateUnitPrice ?? item.sellingPrice;
}

export function effectiveUnitPrice(item: Pick<CartItem, 'sellingPrice' | 'overrideUnitPrice' | 'rateUnitPrice'>): number {
  return item.overrideUnitPrice ?? listUnitPrice(item);
}

export function hasPriceOverride(items: Pick<CartItem, 'overrideUnitPrice'>[]): boolean {
  return items.some((i) => i.overrideUnitPrice !== undefined);
}

// Parses the cashier's typed price: blank clears the override; otherwise a
// positive amount with at most 2 decimals. Returns null for invalid input.
export function parseOverridePrice(raw: string): number | undefined | null {
  const t = raw.trim();
  if (t === '') return undefined;
  if (!/^\d+(\.\d{1,2})?$/.test(t)) return null;
  const n = Number(t);
  return n > 0 ? n : null;
}
