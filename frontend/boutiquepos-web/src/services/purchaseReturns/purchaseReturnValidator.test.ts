// C4 final run, G-04: purchase-return form rules (mirror of PostPurchaseReturn_Handler).
import { describe, it, expect } from 'vitest';
import { getPurchaseReturnError, type ReturnFormState } from './purchaseReturnValidator';
import type { PurchaseReturnEligibleLine } from '../../types/purchaseReturn';

const line: PurchaseReturnEligibleLine = {
  goodsReceiptLineItemId: 'L1', productVariantId: 'V1', sku: 'SKU-1',
  receivedQuantity: 10, returnedQuantity: 6, eligibleQuantity: 4, unitCost: 60, quantityOnHand: 9,
};
const form = (q: string, over: Partial<ReturnFormState> = {}): ReturnFormState => ({
  quantities: { L1: q }, reason: 'Damaged', managerEmail: 'm@x.test', pin: '1234', ...over,
});

describe('getPurchaseReturnError', () => {
  it('accepts a quantity within the remaining eligible quantity', () => {
    expect(getPurchaseReturnError([line], form('4'))).toBeNull();
  });
  it('blocks more than the remaining eligible quantity', () => {
    expect(getPurchaseReturnError([line], form('5'))).toMatch(/only 4 can still be returned/);
  });
  it('blocks more than the stock on hand', () => {
    expect(getPurchaseReturnError([{ ...line, quantityOnHand: 2 }], form('3'))).toMatch(/only 2 in stock/);
  });
  it('requires at least one line', () => {
    expect(getPurchaseReturnError([line], form(''))).toMatch(/at least one line/);
    expect(getPurchaseReturnError([line], form('0'))).toMatch(/at least one line/);
  });
  it('requires a reason and manager approval', () => {
    expect(getPurchaseReturnError([line], form('1', { reason: ' ' }))).toMatch(/Reason/);
    expect(getPurchaseReturnError([line], form('1', { pin: '' }))).toMatch(/PIN/);
  });
  it('rejects negative or malformed quantities', () => {
    expect(getPurchaseReturnError([line], form('-1'))).toMatch(/valid quantity/);
    expect(getPurchaseReturnError([line], form('abc'))).toMatch(/valid quantity/);
  });
});
