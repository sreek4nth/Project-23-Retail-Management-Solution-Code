// W2 slice 6b (NR-09): estimate lines go to the bill with the estimate's quantity, unit, rate and price.
import { describe, it, expect, beforeEach } from 'vitest';
import { clearEstimateHandoff, openLines, peekEstimate, sendToBill, toCartItem } from './estimateToBill';
import type { EstimateLine } from '../../types/estimates';
import type { SellableProductSearchResult } from '../../types/billing';

const tinLine: EstimateLine = {
  lineId: 'l1', lineNumber: 1, productVariantId: 'v1', productId: 'p1', productName: 'Interior emulsion', sku: 'EMU-WHT',
  quantity: 40, unitPrice: 120, unitId: 'tin', enteredUnitCode: 'TIN', enteredUnitFactor: 20, enteredQuantity: 2,
  rateSlot: 2, rateName: 'Dealer', gstRate: 18, taxInclusive: true, taxableAmount: 4067.8, gstAmount: 732.2, lineTotal: 4800,
};
// Stock found now: the price has changed since the estimate (130).
const stock = { productVariantId: 'v1', productId: 'p1', productName: 'Interior emulsion', sku: 'EMU-WHT', sellingPrice: 130,
  gstRate: 18, quantityAvailable: 100, isTaxInclusive: true } as SellableProductSearchResult;

beforeEach(() => sessionStorage.clear());

describe('estimateToBill', () => {
  it('builds a cart line at the estimate price, unit and rate', () => {
    const item = toCartItem(tinLine, 'EST/26-27/0002', stock);
    expect(item).toMatchObject({
      quantity: 40, rateUnitPrice: 120, rateSlot: 2, rateName: 'Dealer', sellingPrice: 130,
      unitId: 'tin', unitCode: 'TIN', unitFactor: 20, enteredQuantity: 2,
      quantityAvailable: 100, estimateLineId: 'l1', estimateNumber: 'EST/26-27/0002',
    });
  });

  it('keeps the hand-off until it is cleared (StrictMode runs the effect twice) and skips billed lines', () => {
    const billed = { ...tinLine, lineId: 'l2', convertedSaleId: 's1' };
    expect(openLines([tinLine, billed]).map((l) => l.lineId)).toEqual(['l1']);
    // The same line (or item) listed twice is taken once.
    expect(openLines([tinLine, tinLine, { ...tinLine, lineId: 'l3' }]).map((l) => l.lineId)).toEqual(['l1']);
    sendToBill({ estimateId: 'e2', estimateNumber: 'EST/26-27/0002', lines: [tinLine] });
    expect(peekEstimate()!.lines).toHaveLength(1);
    expect(peekEstimate()!.lines).toHaveLength(1); // second (StrictMode) read still finds it
    clearEstimateHandoff();
    expect(peekEstimate()).toBeNull();
  });
});
