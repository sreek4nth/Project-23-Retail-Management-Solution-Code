// W4 slice 5 (CTL-04, CTL-06, ADM-11; W4-05): the cashier counts the drawer note by note and the count is sent
// with the close; the approved UPI payee is shown only when a UPI payment is on the bill; an owner/manager marks a
// UPI payment Matched only with a statement reference and Exception only with a note. Synthetic data.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import MyShiftPage from '../../pages/shifts/MyShiftPage';
import PaymentCapturePanel from '../billing/PaymentCapturePanel';
import TenderChecksPanel from '../daybook/TenderChecksPanel';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const shop = { shopId: 's1', legalEntityId: 'e1', legalEntityName: 'Synthetic Paints A', code: 'C1', name: 'Main', capabilities: ['Sell'], counters: [{ counterId: 'c1', code: 'K1', name: 'Counter 1' }] };
vi.mock('../../shop/ShopContext', () => ({
  useShop: () => ({ scope: { allShops: false, shops: [shop] }, currentShop: shop }),
}));

const closeShift = vi.fn();
vi.mock('../../services/shifts/shiftsService', () => ({
  shiftsService: {
    getCurrent: () => Promise.resolve({ shiftId: 'sh1', storeId: 'st1', shopId: 's1', shopName: 'Main', counterId: 'c1', counterName: 'Counter 1',
      openedAt: '2026-12-22T03:30:00Z', businessDate: '2026-12-22', openingFloat: 1000, status: 'Open' }),
    close: (...a: unknown[]) => closeShift(...a),
  },
}));

const getTenders = vi.fn(), checkTender = vi.fn();
vi.mock('../../services/daybook/daybookService', () => ({
  daybookService: { getTenders: (...a: unknown[]) => getTenders(...a), checkTender: (...a: unknown[]) => checkTender(...a) },
}));

let root: Root;
let box: HTMLDivElement;
beforeEach(() => {
  [closeShift, getTenders, checkTender].forEach(f => f.mockReset());
  box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box);
});
afterEach(() => { act(() => root.unmount()); box.remove(); });

const setValue = (el: HTMLInputElement, v: string) => {
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, v);
  el.dispatchEvent(new Event('input', { bubbles: true }));
};
const button = (text: string) => Array.from(box.querySelectorAll('button')).find(b => b.textContent === text)!;
const inputByLabel = (label: string) => box.querySelector(`input[aria-label="${label}"]`) as HTMLInputElement;

describe('cashier close (W4 slice 5)', () => {
  it('counts the drawer note by note and sends the count with the close', async () => {
    closeShift.mockResolvedValue({ shiftCloseId: 'x', version: 1, expectedCash: 1490, countedCash: 1475, variance: -15, businessDatesTouched: '2026-12-22',
      denominations: [{ value: 500, count: 2 }, { value: 200, count: 2 }, { value: 50, count: 1 }, { value: 10, count: 2 }, { value: 5, count: 1 }] });
    await act(async () => { root.render(<MemoryRouter><MyShiftPage /></MemoryRouter>); });

    const toggle = Array.from(box.querySelectorAll('label')).find(l => l.textContent?.includes('Count note by note'))!.querySelector('input')!;
    await act(async () => { toggle.click(); });
    await act(async () => {
      setValue(inputByLabel('Number of ₹500'), '2');
      setValue(inputByLabel('Number of ₹200'), '2');
      setValue(inputByLabel('Number of ₹50'), '1');
      setValue(inputByLabel('Number of ₹10'), '2');
      setValue(inputByLabel('Number of ₹5'), '1');
    });
    expect(box.querySelector('[data-testid="denomination-total"]')!.textContent).toContain('1475.00');
    expect((box.querySelector('#counted-cash') as HTMLInputElement).value).toBe('1475.00');

    await act(async () => { button('Close shift').click(); });
    expect(closeShift).toHaveBeenCalledWith('sh1', expect.objectContaining({
      countedCash: 1475,
      denominations: [{ value: 500, count: 2 }, { value: 200, count: 2 }, { value: 50, count: 1 }, { value: 10, count: 2 }, { value: 5, count: 1 }],
    }));
    expect(box.querySelector('[data-testid="closed-denominations"]')!.textContent).toContain('₹500 × 2');
  });

  it('shows the approved UPI payee only when a UPI payment is on the bill', async () => {
    const payee = { vpa: 'syntheticshop@bank', name: 'Synthetic Paints A' };
    await act(async () => { root.render(<PaymentCapturePanel grandTotal={500} splits={[{ id: '1', paymentMode: 'Cash', amount: 500 }]} onChange={() => {}} upiPayee={payee} />); });
    expect(box.querySelector('[data-testid="upi-payee"]')).toBeNull();

    await act(async () => { root.render(<PaymentCapturePanel grandTotal={500} splits={[{ id: '1', paymentMode: 'UPI', amount: 500 }]} onChange={() => {}} upiPayee={payee} />); });
    const shown = box.querySelector('[data-testid="upi-payee"]')!.textContent!;
    expect(shown).toContain('syntheticshop@bank');
    expect(shown).toContain('not a bank check');

    await act(async () => { root.render(<PaymentCapturePanel grandTotal={500} splits={[{ id: '1', paymentMode: 'UPI', amount: 500 }]} onChange={() => {}} upiPayee={null} />); });
    expect(box.querySelector('[data-testid="upi-payee"]')).toBeNull();
  });

  it('marks a UPI payment Matched only with a statement reference, and Exception only with a note', async () => {
    const item = { sourceType: 'SaleTender', sourceId: 'p1', at: '2026-12-22T06:00:00Z', paymentMode: 'UPI', amount: 300, reference: 'UPI-SYN-1',
      document: 'Bill SYN/1', cancelled: false, state: 'Recorded', settlementReference: null, note: null, checkedBy: null, checkedAt: null };
    getTenders.mockResolvedValue({ shopId: 's1', businessDate: '2026-12-22', items: [item], totals: [{ state: 'Recorded', count: 1, amount: 300 }, { state: 'Matched', count: 0, amount: 0 }, { state: 'Exception', count: 0, amount: 0 }] });
    checkTender.mockResolvedValue({ ...item, state: 'Matched' });
    await act(async () => { root.render(<TenderChecksPanel shopId="s1" date="2026-12-22" />); });
    expect(box.querySelector('[data-testid="tender-totals"]')!.textContent).toContain('Not checked: 1');

    await act(async () => { button('Matched').click(); });
    await act(async () => { button('Save').click(); });
    expect(checkTender).not.toHaveBeenCalled();
    expect(box.querySelector('[role="alert"]')!.textContent).toContain('statement');

    await act(async () => { setValue(inputByLabel('Statement reference'), 'STMT-SYN-77'); });
    await act(async () => { button('Save').click(); });
    expect(checkTender).toHaveBeenCalledWith({ sourceType: 'SaleTender', sourceId: 'p1', state: 'Matched', settlementReference: 'STMT-SYN-77', note: undefined });

    checkTender.mockReset();
    await act(async () => { button('Exception').click(); });
    await act(async () => { button('Save').click(); });
    expect(checkTender).not.toHaveBeenCalled();
    await act(async () => { setValue(inputByLabel('What is wrong'), 'Not on statement'); });
    await act(async () => { button('Save').click(); });
    expect(checkTender).toHaveBeenCalledWith({ sourceType: 'SaleTender', sourceId: 'p1', state: 'Exception', settlementReference: undefined, note: 'Not on statement' });
  });
});
