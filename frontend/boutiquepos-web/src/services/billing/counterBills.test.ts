// W5.1-1 (POS-13): previous bills of this counter in this browser session.
import { describe, it, expect, beforeEach } from 'vitest';
import { listCounterBills, recordCounterBill } from './counterBills';

describe('counter bills (W5.1-1)', () => {
  beforeEach(() => sessionStorage.clear());
  it('keeps the newest first, each bill once, at most 20', () => {
    for (let i = 1; i <= 22; i++) recordCounterBill({ saleId: `s${i}`, invoiceNumber: `INV-${i}`, grandTotal: i, at: '2026-12-24T00:00:00Z' });
    recordCounterBill({ saleId: 's21', invoiceNumber: 'INV-21', grandTotal: 21, at: '2026-12-24T00:01:00Z' });
    const list = listCounterBills();
    expect(list).toHaveLength(20);
    expect(list[0].saleId).toBe('s21');
    expect(list.filter((b) => b.saleId === 's21')).toHaveLength(1);
    sessionStorage.setItem('counterBills.v1', 'broken');
    expect(listCounterBills()).toEqual([]);
  });
});
