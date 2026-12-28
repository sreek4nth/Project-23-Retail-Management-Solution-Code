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

// W7-4 (GAP-W7-003): a pack barcode adds 1 of its unit; refusals come back with their reason.
describe('scanToCart pack barcodes', () => {
  const boxHit = { productVariantId: 'a', sku: 'PUTTY-1KG', quantityAvailable: 20, scannedUnitId: 'u-box', scannedUnitCode: 'BOX', scannedUnitFactor: 12 };

  it('passes the pack unit to the cart', async () => {
    const addToCart = vi.fn().mockReturnValue(true);
    const result = await scanToCart('BOX-PUTTY', vi.fn().mockResolvedValue({ data: [boxHit] }), addToCart);
    expect(result.ok).toBe(true);
    expect(addToCart).toHaveBeenCalledWith(boxHit);
  });

  it('refuses a pack when less than one whole pack is in stock', async () => {
    const addToCart = vi.fn();
    const result = await scanToCart('BOX-PUTTY', vi.fn().mockResolvedValue({ data: [{ ...boxHit, quantityAvailable: 11 }] }), addToCart);
    expect(result).toEqual({ ok: false, message: 'Out of stock for 1 BOX' });
    expect(addToCart).not.toHaveBeenCalled();
  });

  it('shows the reason the cart gives', async () => {
    const result = await scanToCart('BOX-PUTTY', vi.fn().mockResolvedValue({ data: [boxHit] }), () => 'Not added: PUTTY-1KG is already in the bill in PCS');
    expect(result).toEqual({ ok: false, message: 'Not added: PUTTY-1KG is already in the bill in PCS' });
  });
});

describe('scan unit rules (W7-4)', () => {
  const unit = { unitId: 'u-box', code: 'BOX', factor: 12 };
  it('reads the pack unit of a lookup result', async () => {
    const { scanUnitOf } = await import('./scannerService');
    expect(scanUnitOf({ scannedUnitId: 'u-box', scannedUnitCode: 'BOX', scannedUnitFactor: 12 })).toEqual(unit);
    expect(scanUnitOf({})).toBeNull();
    expect(scanUnitOf({ scannedUnitId: null, scannedUnitFactor: null })).toBeNull();
  });

  it('never mixes units on one line', async () => {
    const { scanUnitRefusal } = await import('./scannerService');
    expect(scanUnitRefusal(undefined, 'PUTTY-1KG', unit)).toBeNull();                              // new line
    expect(scanUnitRefusal({ unitId: 'u-box', unitCode: 'BOX' }, 'PUTTY-1KG', unit)).toBeNull();    // grows by 1 BOX
    expect(scanUnitRefusal({}, 'PUTTY-1KG', null)).toBeNull();                                     // grows by 1 PCS
    expect(scanUnitRefusal({}, 'PUTTY-1KG', unit)).toContain('already in the bill in its base unit; this code is for 1 BOX');
    expect(scanUnitRefusal({ unitId: 'u-box', unitCode: 'BOX' }, 'PUTTY-1KG', null)).toContain('already in the bill in BOX; this code is for 1 base unit');
    expect(scanUnitRefusal({ estimateLineId: 'e1' }, 'PUTTY-1KG', unit)).toBeNull();               // estimate lines keep their rule
  });
});
