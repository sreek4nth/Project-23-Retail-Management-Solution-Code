import type { CartItem } from '../../types/billing';

/**
 * D-CORE-1 (Option A): frontend mirror of the backend duplicate-variant check.
 * The backend rejects duplicates at the API boundary with 400 Bad Request; this
 * function gives the cashier a clear pre-submit error before the network call.
 *
 * Returns null if the cart is valid, or a user-facing error message otherwise.
 */
export function validateCartForCheckout(items: CartItem[]): string | null {
  if (items.length === 0) {
    return 'Add at least one item to the cart.';
  }

  const seen = new Set<string>();
  for (const item of items) {
    if (seen.has(item.productVariantId)) {
      return `Duplicate product variant in cart: ${item.productName} (${item.sku}). Please combine quantities into a single line.`;
    }
    seen.add(item.productVariantId);

    if (!Number.isFinite(item.quantity) || item.quantity <= 0) {
      return `Invalid quantity for ${item.productName} (${item.sku}).`;
    }

    if (item.quantity > item.quantityAvailable) {
      return `Quantity for ${item.productName} (${item.sku}) exceeds available stock (${item.quantityAvailable}).`;
    }
  }

  return null;
}
