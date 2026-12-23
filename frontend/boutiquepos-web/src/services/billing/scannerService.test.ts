import { describe, it, expect, vi } from 'vitest';
import { scanToCart } from './scannerService';

// W2 slice 1 (GAP-W0-001): the scanner adds only an exact, single match.
describe('scanToCart exact lookup', () => {
  it('refuses when more than one product has the same code', async () => {
    const search = vi.fn().mockResolvedValue({
      data: [
        { productVariantId: 'a', quantityAvailable: 5 },
        { productVariantId: 'b', quantityAvailable: 5 },
      ],
    });
    const addToCart = vi.fn();
    const result = await scanToCart('8901000001001', search, addToCart);
    expect(result.ok).toBe(false);
    expect(addToCart).not.toHaveBeenCalled();
  });

  it('adds the single exact match', async () => {
    const search = vi.fn().mockResolvedValue({ data: [{ productVariantId: 'a', quantityAvailable: 5 }] });
    const addToCart = vi.fn();
    const result = await scanToCart('8901000001001', search, addToCart);
    expect(result.ok).toBe(true);
    expect(addToCart).toHaveBeenCalledWith({ productVariantId: 'a', quantityAvailable: 5 });
  });

  // W5.1-0b (F-69): no "Added" when the cart did not change (all the stock is already in the bill).
  it('does not report success when nothing was added', async () => {
    const search = vi.fn().mockResolvedValue({ data: [{ productVariantId: 'a', quantityAvailable: 1 }] });
    const result = await scanToCart('8901000001001', search, () => false);
    expect(result.ok).toBe(false);
    expect(result.message).toContain('Not added');
  });
});
