// C4 P0-5: manual price override helpers.
import { describe, it, expect } from 'vitest';
import { effectiveUnitPrice, hasPriceOverride, parseOverridePrice } from './priceOverride';

describe('priceOverride', () => {
  it('uses the override when set, else the catalogue price', () => {
    expect(effectiveUnitPrice({ sellingPrice: 100 })).toBe(100);
    expect(effectiveUnitPrice({ sellingPrice: 100, overrideUnitPrice: 80 })).toBe(80);
  });

  it('detects any overridden line', () => {
    expect(hasPriceOverride([{}, {}])).toBe(false);
    expect(hasPriceOverride([{}, { overrideUnitPrice: 5 }])).toBe(true);
  });

  it('parses typed prices: blank clears, invalid is null', () => {
    expect(parseOverridePrice('')).toBeUndefined();
    expect(parseOverridePrice('  ')).toBeUndefined();
    expect(parseOverridePrice('80')).toBe(80);
    expect(parseOverridePrice('80.5')).toBe(80.5);
    expect(parseOverridePrice('80.25')).toBe(80.25);
    expect(parseOverridePrice('80.125')).toBeNull();
    expect(parseOverridePrice('0')).toBeNull();
    expect(parseOverridePrice('-5')).toBeNull();
    expect(parseOverridePrice('abc')).toBeNull();
  });
});
