// W3 slice 3 (GAP-W2-018): the ledger shows the stored movement type, not "Adjustment" for all.
import { describe, it, expect } from 'vitest';
import { movementLabel } from './InventoryLedgerPage';

describe('ledger movement labels (W3 slice 3)', () => {
  it('names each stored type', () => {
    expect(movementLabel('Sale')).toBe('Sale');
    expect(movementLabel('GoodsReceipt')).toBe('Goods receipt');
    expect(movementLabel('PurchaseReturn')).toBe('Purchase return');
    expect(movementLabel('SaleReturn')).toBe('Sale return');
    expect(movementLabel('Adjustment')).toBe('Adjustment');
    expect(movementLabel('SomethingNew')).toBe('SomethingNew');
  });
});
