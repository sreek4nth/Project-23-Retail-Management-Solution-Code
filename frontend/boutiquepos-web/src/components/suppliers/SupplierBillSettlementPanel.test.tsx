// W3 slice 4 (check W3-02): the settlement panel shows the unchanged bill, the ledger and the amount owed,
// gives a cash discount only when none is active, and asks a reason before a reversal.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import SupplierBillSettlementPanel from './SupplierBillSettlementPanel';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const getSettlement = vi.fn();
const postCashDiscount = vi.fn();
const reverseCashDiscount = vi.fn();
vi.mock('../../services/supplierBills/supplierBillService', () => ({
  supplierBillService: {
    getSettlement: (...a: unknown[]) => getSettlement(...a),
    postCashDiscount: (...a: unknown[]) => postCashDiscount(...a),
    reverseCashDiscount: (...a: unknown[]) => reverseCashDiscount(...a),
  },
}));

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { [getSettlement, postCashDiscount, reverseCashDiscount].forEach(f => f.mockReset()); box = document.createElement('div'); root = createRoot(box); });
afterEach(() => act(() => root.unmount()));

const base = {
  supplierBillId: 'b1', billNumber: 'SPD/C1', billDate: '2026-12-01', state: 'Posted', grandTotal: 1180,
  dueDate: '2026-12-31', termsCashDiscountPercent: 2, cashDiscountUntil: '2026-12-11',
};
function set(label: string, value: string) {
  const el = box.querySelector<HTMLInputElement>(`[aria-label="${label}"]`)!;
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, value);
  el.dispatchEvent(new Event('input', { bubbles: true }));
}
const button = (text: string) => Array.from(box.querySelectorAll('button')).find(b => b.textContent === text);

describe('SupplierBillSettlementPanel (W3 slice 4)', () => {
  it('gives a cash discount when none is active', async () => {
    getSettlement.mockResolvedValueOnce({ ...base, cashDiscounts: [], netOwed: 1180,
      ledger: [{ occurredAt: '2026-12-01T10:00:00Z', movementType: 'BillPosted', amountDelta: 1180, reason: 'Supplier bill SPD/C1 posted' }] });
    await act(async () => { root.render(<SupplierBillSettlementPanel supplierBillId="b1" />); });
    expect(box.querySelector('[data-testid="net-owed"]')!.textContent).toBe('Owed now ₹1,180.00');
    expect(box.textContent).toContain('cash discount 2% until 2026-12-11');

    await act(async () => { set('Cash discount amount', '2000'); });
    await act(async () => { button('Give cash discount')!.click(); });
    expect(postCashDiscount).not.toHaveBeenCalled();
    expect(box.textContent).toContain('cannot be more than the bill total');

    postCashDiscount.mockResolvedValue({});
    getSettlement.mockResolvedValueOnce({ ...base, netOwed: 1156.4,
      cashDiscounts: [{ cashDiscountId: 'cd1', discountDate: '2026-12-05', amount: 23.6, withinTerms: true, status: 'Posted' }],
      ledger: [] });
    await act(async () => { set('Cash discount amount', '23.60'); set('Cash discount reference', 'CN-1'); });
    await act(async () => { button('Give cash discount')!.click(); });
    expect(postCashDiscount).toHaveBeenCalledWith('b1', expect.objectContaining({ amount: 23.6, reference: 'CN-1' }));
    expect(box.querySelector('[data-testid="net-owed"]')!.textContent).toBe('Owed now ₹1,156.40');
    expect(button('Give cash discount')).toBeUndefined();
    expect(box.textContent).toContain('(within terms)');
  });

  it('needs a reason to reverse the active cash discount', async () => {
    getSettlement.mockResolvedValue({ ...base, netOwed: 1156.4, ledger: [],
      cashDiscounts: [{ cashDiscountId: 'cd1', discountDate: '2026-12-20', amount: 23.6, withinTerms: false, status: 'Posted' }] });
    reverseCashDiscount.mockResolvedValue({});
    await act(async () => { root.render(<SupplierBillSettlementPanel supplierBillId="b1" />); });
    expect(box.textContent).toContain('(outside the agreed period)');
    await act(async () => { button('Reverse cash discount')!.click(); });
    expect(reverseCashDiscount).not.toHaveBeenCalled();
    await act(async () => { set('Reversal reason', 'Paid late'); });
    await act(async () => { button('Reverse cash discount')!.click(); });
    expect(reverseCashDiscount).toHaveBeenCalledWith('cd1', 'Paid late');
  });
});
