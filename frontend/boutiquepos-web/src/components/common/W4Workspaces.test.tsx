// W4 slice 8 (UX-05; Set 02 contract 07): the delivery, accounts and cashier workspaces
//   - a lost answer keeps the same operation ID, shows "Check status" and never a success; a refusal forgets the ID;
//   - switching shop clears the old DayBook and ignores a late answer for the old shop (no mixed-scope data);
//   - a refused page shows a safe way back;
//   - keyboard: Enter saves a delivery step, Escape closes the credit approval and focus starts inside it.
// Synthetic data.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { AxiosError, AxiosHeaders } from 'axios';
import { sendWithOperationKey, UncertainResult } from '../../services/operations/operationKey';
import CreditOverLimitApproval from '../billing/CreditOverLimitApproval';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const shops = [
  { shopId: 's1', legalEntityId: 'e1', legalEntityName: 'Synthetic Paints A', code: 'C1', name: 'Main', capabilities: [] },
  { shopId: 's2', legalEntityId: 'e1', legalEntityName: 'Synthetic Paints A', code: 'C2', name: 'Town', capabilities: [] },
];
vi.mock('../../shop/ShopContext', () => ({ useShop: () => ({ scope: { allShops: true, shops }, currentShop: shops[0], error: '' }) }));

const get = vi.fn(), close = vi.fn(), getTenders = vi.fn(), list = vi.fn(), step = vi.fn();
vi.mock('../../services/daybook/daybookService', () => ({
  daybookService: { get: (...a: unknown[]) => get(...a), close: (...a: unknown[]) => close(...a), getTenders: (...a: unknown[]) => getTenders(...a), recordExpense: vi.fn() },
}));
vi.mock('../../services/deliveries/deliveriesService', () => ({
  deliveriesService: { list: (...a: unknown[]) => list(...a), step: (...a: unknown[]) => step(...a), bill: vi.fn(), places: vi.fn(), create: vi.fn() },
}));

import DayBookPage from '../../pages/reconciliation/DayBookPage';
import DeliveriesPage from '../../pages/deliveries/DeliveriesPage';

const book = (shopName: string) => ({
  shopId: 's1', shopCode: 'C1', shopName, legalEntityId: 'e1', legalEntityName: 'Synthetic Paints A', businessDate: '2026-12-22',
  timezoneId: 'Asia/Kolkata', cutoffLocal: '04:00:00', generatedAt: '2026-12-22T12:00:00Z', status: 'Open',
  drawer: [{ key: 'ExpectedCash', label: 'Expected cash in drawer', amount: 100 }], nonCash: [], credit: [],
  expectedCash: 100, countedCash: 100, variance: 0, openShifts: 0, shifts: [], expenses: [], closes: [], latePostings: [], changes: [], tenders: [],
});
const httpError = (status: number) => {
  const err = new AxiosError('refused', 'ERR_BAD_REQUEST');
  err.response = { status, data: { error: 'Refused for this test', code: 'x' }, statusText: '', headers: {}, config: { headers: new AxiosHeaders() } };
  return err;
};

let root: Root;
let box: HTMLDivElement;
beforeEach(() => {
  [get, close, getTenders, list, step].forEach(f => f.mockReset());
  getTenders.mockResolvedValue({ shopId: 's1', businessDate: '2026-12-22', items: [], totals: [] });
  sessionStorage.clear();
  box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box);
});
afterEach(() => { act(() => root.unmount()); box.remove(); });

const button = (text: string) => Array.from(box.querySelectorAll('button')).find(b => b.textContent === text)!;

describe('operation ID (W4 slice 8)', () => {
  it('keeps the same ID after a lost answer and forgets it after a refusal', async () => {
    const keys: string[] = [];
    const lost = () => sendWithOperationKey('slot-a', async key => { keys.push(key); throw new AxiosError('Network Error', 'ERR_NETWORK'); });
    await expect(lost()).rejects.toBeInstanceOf(UncertainResult);
    await expect(lost()).rejects.toBeInstanceOf(UncertainResult);
    expect(keys[0]).toBe(keys[1]);                           // pressing again sends the same ID: no double posting

    await expect(sendWithOperationKey('slot-a', async key => { keys.push(key); throw httpError(409); })).rejects.toBeInstanceOf(AxiosError);
    await sendWithOperationKey('slot-a', async key => { keys.push(key); return 'ok'; });
    expect(keys[3]).not.toBe(keys[0]);                       // after a clear refusal a new request gets a new ID
  });
});

describe('W4 workspaces (W4 slice 8)', () => {
  it('clears the old DayBook when the shop changes and ignores a late answer for the old shop', async () => {
    let resolveOld: (v: unknown) => void = () => {};
    get.mockImplementationOnce(() => new Promise(r => { resolveOld = r; }))
       .mockImplementationOnce(() => Promise.resolve(book('Town')));
    await act(async () => { root.render(<MemoryRouter><DayBookPage /></MemoryRouter>); });
    expect(box.querySelector('[data-testid="loading-notice"]')).not.toBeNull();

    const select = box.querySelector('select[aria-label="Shop"]') as HTMLSelectElement;
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')!.set!.call(select, 's2');
      select.dispatchEvent(new Event('change', { bubbles: true }));
    });
    expect(box.textContent).toContain('Town');
    await act(async () => { resolveOld(book('Main')); });    // the late answer for shop 1 arrives
    expect(box.textContent).toContain('C1 · Town');
    expect(box.textContent!.split('Main').length - 1).toBe(1);   // "Main" only in the shop list, not as the book shown
  });

  it('shows "Check status" with the operation ID when the close answer is lost, and no success', async () => {
    get.mockResolvedValue(book('Main'));
    close.mockRejectedValue(new UncertainResult('op-synthetic-123'));
    await act(async () => { root.render(<MemoryRouter><DayBookPage /></MemoryRouter>); });
    await act(async () => { button('Close day').click(); });
    const notice = box.querySelector('[data-testid="uncertain-notice"]')!;
    expect(notice.textContent).toContain('op-synthetic-123');
    expect(notice.querySelector('a')!.getAttribute('href')).toBe('/operations?key=op-synthetic-123');
    expect(box.querySelector('[data-testid="daybook-status"]')!.textContent).toBe('Not closed');
  });

  it('shows a safe way back when the shop is refused', async () => {
    get.mockRejectedValue(httpError(403));
    await act(async () => { root.render(<MemoryRouter><DayBookPage /></MemoryRouter>); });
    const denied = box.querySelector('[data-testid="denied-notice"]')!;
    expect(denied.textContent).toContain('Refused for this test');
    expect(denied.querySelector('a')!.getAttribute('href')).toBe('/');
  });

  it('saves a delivery step with Enter', async () => {
    list.mockResolvedValue([{
      deliveryTaskId: 't1', taskNumber: 'DLV/1', invoiceNumber: 'SYN/1', issuingShop: 'C1 · Main', issuingLegalEntity: 'Synthetic Paints A', issuingShopId: 's1',
      supplyingShop: 'C2 · Town', supplyingPlace: 'Shop C2 · Town', supplyingShopId: 's2', state: 'Pending', customerName: null, customerMobile: null,
      deliveryAddress: null, note: null, failedAttempts: 0, lastFailureReason: null, createdAt: '2026-12-22T06:00:00Z', deliveredAt: null, receivedBy: null,
      cancelReason: null, canDeliver: true, canCancel: false, lines: [], events: [],
    }]);
    step.mockResolvedValue({});
    await act(async () => { root.render(<MemoryRouter><DeliveriesPage /></MemoryRouter>); });
    await act(async () => { button('Mark delivered').click(); });
    const input = box.querySelector('input[aria-label="Received by"]') as HTMLInputElement;
    expect(document.activeElement).toBe(input);
    await act(async () => { input.form!.requestSubmit(); });
    expect(step).toHaveBeenCalledWith('t1', 'delivered', '');
  });

  it('starts the credit approval with focus inside and closes it with Escape', async () => {
    const cancel = vi.fn();
    await act(async () => { root.render(<CreditOverLimitApproval customerId="c1" creditAmount={200} onApproved={() => {}} onCancel={cancel} />); });
    expect(document.activeElement).toBe(box.querySelector('input[aria-label="Approver email"]'));
    await act(async () => { box.querySelector('form')!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })); });
    expect(cancel).toHaveBeenCalled();
  });
});
