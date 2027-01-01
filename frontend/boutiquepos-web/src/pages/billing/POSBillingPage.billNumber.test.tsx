// ENH-16 / REQ-08: the counter's Bill summary shows the number the next bill would get (marked NEXT), today's date
// and the time, and after saving the last bill's real number (marked SAVED). The next number is read again for the
// new bill. Nothing is reserved: the number comes from a read-only call.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const get = vi.fn();
const post = vi.fn();
vi.mock('../../api/apiClient', () => ({ default: { get: (...a: unknown[]) => get(...a), post: (...a: unknown[]) => post(...a) } }));
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ user: { userId: 'u1', fullName: 'Demo Cashier', role: 'Cashier', email: 'cashier@demo.test' }, isAuthenticated: true }) }));

import POSBillingPage from './POSBillingPage';
import CounterBillHeader from '../../components/counter/CounterBillHeader';
import { salesService } from '../../services/billing/salesService';

const PAINT = { productVariantId: 'v1', productId: 'p1', productName: 'Synthetic emulsion 1 L', productCode: 'SYN-EM', sku: 'SYN-EM1', categoryName: 'Paints', sellingPrice: 118, gstRate: 18, quantityAvailable: 10, isTaxInclusive: true };

let box: HTMLDivElement; let root: Root;
let next = 'INV/26-27/0119';
const tick = async () => { await act(async () => { await new Promise((r) => setTimeout(r, 0)); }); };
const until = async (ok: () => boolean) => { for (let i = 0; i < 100 && !ok(); i++) await tick(); };
const q = (id: string) => box.querySelector(`[data-testid="${id}"]`) as HTMLElement | null;
const key = async (k: string, init: KeyboardEventInit = {}, target: EventTarget = document.activeElement ?? window) => {
  await act(async () => { target.dispatchEvent(new KeyboardEvent('keydown', { key: k, bubbles: true, cancelable: true, ...init })); });
};
const scan = async (code: string) => {
  const input = q('scanner-input') as HTMLInputElement;
  input.focus();
  await act(async () => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, code);
    input.dispatchEvent(new Event('input', { bubbles: true }));
  });
  await key('Enter', {}, input);
};

beforeEach(async () => {
  sessionStorage.clear(); localStorage.clear(); salesService.startNextBill();
  get.mockReset(); post.mockReset(); next = 'INV/26-27/0119';
  get.mockImplementation((url: string, cfg?: { params?: { searchTerm?: string; exact?: boolean } }) => {
    if (url === '/sales/next-invoice-number') return Promise.resolve({ data: { nextInvoiceNumber: next, asOfUtc: '2027-01-01T08:45:00Z', isExpected: true } });
    if (url === '/product-search' && cfg?.params?.exact) return Promise.resolve({ data: cfg.params.searchTerm === 'SYN-EM1' ? [PAINT] : [] });
    return Promise.resolve({ data: [] });
  });
  box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box);
  await act(async () => { root.render(<MemoryRouter><POSBillingPage counterMode /></MemoryRouter>); });
  await tick();
});
afterEach(() => { act(() => root.unmount()); box.remove(); });

describe('counter bill number and date (ENH-16)', () => {
  it('shows the next number as NEXT with today\'s date, then the saved number, then the next one for the new bill', async () => {
    await until(() => q('counter-next-number')?.textContent === 'INV/26-27/0119');
    expect(q('counter-bill-head')!.textContent).toContain('NEXT');
    expect(q('counter-now')!.textContent).toContain(String(new Date().getFullYear()));
    expect(q('counter-last-bill')).toBeNull();

    post.mockResolvedValue({ data: { saleId: 's-119', invoiceNumber: 'INV/26-27/0119', invoiceDate: '2027-01-01', grandTotal: 118, items: [], subTotal: 118, itemDiscountTotal: 0, invoiceDiscountAmount: 0, taxableTotal: 100, gstTotal: 18 } });
    await scan('SYN-EM1');
    await until(() => q('counter-net-payable')?.textContent === '₹118.00');
    await key('F8', {}, q('scanner-input')!);
    await until(() => !!q('counter-tender-dialog'));
    await key('1', { altKey: true }, q('counter-tender-dialog')!);
    await until(() => q('counter-tender-dialog')?.querySelector('[data-testid="counter-received"]')?.textContent === '₹118.00');
    next = 'INV/26-27/0120';
    await key('F9', {}, q('counter-tender-dialog')!);
    await until(() => !!q('counter-last-bill'));

    expect(q('counter-last-bill')!.textContent).toContain('INV/26-27/0119');
    expect(q('counter-last-bill')!.textContent).toContain('SAVED');
    expect(q('counter-last-bill')!.textContent).toContain('₹118.00');

    await key('Enter', {}, document.body); // next bill
    await until(() => q('counter-next-number')?.textContent === 'INV/26-27/0120');
    expect(q('counter-next-number')!.textContent).toBe('INV/26-27/0120');
    expect(q('counter-last-bill')!.textContent).toContain('INV/26-27/0119'); // stays until the next save
    expect(get.mock.calls.filter(([u]) => u === '/sales/next-invoice-number').length).toBeGreaterThanOrEqual(2);
    expect(post.mock.calls.filter(([u]) => u === '/sales/next-invoice-number').length).toBe(0); // never reserves
  });

  it('shows a dash and no NEXT tag when the number cannot be read; the date still shows', async () => {
    const host = document.createElement('div'); document.body.appendChild(host);
    const r = createRoot(host);
    await act(async () => { r.render(<CounterBillHeader nextNumber={null} lastSaved={null} now={new Date(2027, 0, 1, 14, 15)} />); });
    expect(host.querySelector('[data-testid="counter-next-number"]')!.textContent).toBe('—');
    expect(host.textContent).not.toContain('NEXT');
    const when = host.querySelector('[data-testid="counter-now"]')!.textContent!;
    expect(when).toContain('2027');
    expect(when).toContain('Jan');
    expect(when).toMatch(/2:15/);
    act(() => r.unmount()); host.remove();
  });
});
