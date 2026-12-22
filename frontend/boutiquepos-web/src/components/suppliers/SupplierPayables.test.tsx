// W4 slice 3 (NR-17; W4-02; G-19): the supplier payment window shows what is owed in these books, stops a
// payment above it and sends chosen bills; the payments panel reverses a UPI payment with a reason and offers
// no reversal for cash. Synthetic data.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import RecordSupplierPaymentModal from './RecordSupplierPaymentModal';
import SupplierPaymentsPanel from './SupplierPaymentsPanel';
import type { SupplierPaymentItem } from '../../types/supplier';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const recordPayment = vi.fn(), getOpenBills = vi.fn(), getPayments = vi.fn(), reversePayment = vi.fn();
vi.mock('../../services/supplier/supplierService', () => ({
  supplierService: {
    recordPayment: (...a: unknown[]) => recordPayment(...a), getOpenBills: (...a: unknown[]) => getOpenBills(...a),
    getPayments: (...a: unknown[]) => getPayments(...a), reversePayment: (...a: unknown[]) => reversePayment(...a),
  },
}));

let root: Root;
let box: HTMLDivElement;
beforeEach(() => {
  [recordPayment, getOpenBills, getPayments, reversePayment].forEach(f => f.mockReset());
  getOpenBills.mockResolvedValue({ shopId: 's1', legalEntityId: 'e1', totalOpen: 500, bills: [
    { supplierBillId: 'b1', billNumber: 'SYN-301', postedAt: '2026-12-01T00:00:00Z', amount: 300, open: 300, ageDays: 21 },
    { supplierBillId: 'b2', billNumber: 'SYN-302', postedAt: '2026-12-20T00:00:00Z', amount: 200, open: 200, ageDays: 2 },
  ] });
  recordPayment.mockResolvedValue({ supplierPaymentId: 'p1', amount: 250, supplierBalanceAfter: 250 });
  box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box);
});
afterEach(() => { act(() => root.unmount()); box.remove(); });

const setValue = (el: HTMLInputElement, v: string) => {
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, v);
  el.dispatchEvent(new Event('input', { bubbles: true }));
};
const submit = () => act(async () => { box.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })); });

describe('supplier payables (W4 slice 3)', () => {
  it('stops a payment above what is owed and sends the chosen bills', async () => {
    await act(async () => { root.render(<RecordSupplierPaymentModal supplierId="sup1" supplierName="Synthetic Paint Distributors" onRecorded={() => {}} onCancel={() => {}} />); });
    expect(box.querySelector('[data-testid="supplier-owed"]')!.textContent).toContain('₹500.00');
    const amount = box.querySelector('input[type="number"]') as HTMLInputElement;
    await act(async () => { setValue(amount, '600'); });
    await submit();
    expect(recordPayment).not.toHaveBeenCalled();
    expect(box.textContent).toContain('more than the ₹500.00 owed');

    await act(async () => { setValue(amount, '250'); });
    const choose = Array.from(box.querySelectorAll('label')).find(l => l.textContent?.includes('Choose bills'))!.querySelector('input')!;
    await act(async () => { choose.click(); });
    await act(async () => { (box.querySelector('input[aria-label="Pay SYN-302"]') as HTMLInputElement).click(); });
    await submit();
    expect(recordPayment).toHaveBeenCalledTimes(1);
    expect(recordPayment.mock.calls[0][0].allocations).toEqual([{ supplierBillId: 'b2', amount: 200 }]);
  });

  it('reverses a UPI payment with a reason and offers no reversal for cash', async () => {
    const upi: SupplierPaymentItem = { supplierPaymentId: 'p1', paymentDate: '2026-12-22', amount: 600, paymentMode: 'UPI', reference: 'NEFT-SYN-1',
      legalEntityId: 'e1', reversedAt: null, reversalReason: null, bills: [{ billNumber: 'SYN-1001', amount: 600, reversed: false }] };
    const cash: SupplierPaymentItem = { ...upi, supplierPaymentId: 'p2', paymentMode: 'Cash', reference: 'CASH-SYN-1', amount: 100 };
    getPayments.mockResolvedValueOnce([upi, cash]).mockResolvedValue([{ ...upi, reversedAt: '2026-12-22T10:00:00Z' }, cash]);
    reversePayment.mockResolvedValue({ ...upi, reversedAt: '2026-12-22T10:00:00Z' });
    await act(async () => { root.render(<SupplierPaymentsPanel supplierId="sup1" />); });
    const cashRow = box.querySelector('[data-testid="payment-CASH-SYN-1"]')!;
    expect(cashRow.textContent).not.toContain('Reverse');
    const upiRow = () => box.querySelector('[data-testid="payment-NEFT-SYN-1"]')!;
    expect(upiRow().textContent).toContain('SYN-1001 ₹600.00');
    await act(async () => { (Array.from(upiRow().querySelectorAll('button')).find(b => b.textContent === 'Reverse')!).click(); });
    await act(async () => { setValue(upiRow().querySelector('input[aria-label="Reason for reversal"]') as HTMLInputElement, 'Synthetic wrong amount'); });
    await act(async () => { (Array.from(upiRow().querySelectorAll('button')).find(b => b.textContent === 'Confirm reversal')!).click(); });
    expect(reversePayment).toHaveBeenCalledWith('p1', 'Synthetic wrong amount');
    expect(upiRow().textContent).toContain('Reversed');
  });
});
