// W5.1-1 (check W5.1-01): the full-screen counter, driven by keys only.
//   - repeated scans of one code are all kept (exactly once per Enter); an unknown code adds nothing and is put
//     in the item search while the focus stays in the scan box;
//   - payable, received and change are shown; F8 opens payment; Alt+1 puts the bill on cash; F9 completes once
//     even when pressed twice; the bill is listed under previous bills;
//   - a scan while the saved bill is shown is not added; Enter starts the next bill;
//   - Ctrl+Backspace asks before clearing; Esc keeps the bill; a counter key typed in a payment field does nothing.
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
import { salesService } from '../../services/billing/salesService';

const PAINT = { productVariantId: 'v1', productId: 'p1', productName: 'Synthetic emulsion 1 L', productCode: 'SYN-EM', sku: 'SYN-EM1', categoryName: 'Paints', sellingPrice: 118, gstRate: 18, quantityAvailable: 10, isTaxInclusive: true };

let box: HTMLDivElement; let root: Root;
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
  get.mockReset(); post.mockReset();
  get.mockImplementation((url: string, cfg?: { params?: { searchTerm?: string; exact?: boolean } }) => {
    if (url === '/product-search' && cfg?.params?.exact) return Promise.resolve({ data: cfg.params.searchTerm === 'SYN-EM1' ? [PAINT] : [] });
    if (url === '/product-search') return Promise.resolve({ data: [] });
    return Promise.resolve({ data: [] });
  });
  box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box);
  await act(async () => { root.render(<MemoryRouter><POSBillingPage counterMode /></MemoryRouter>); });
  await tick();
});
afterEach(() => { act(() => root.unmount()); box.remove(); });

describe('full-screen counter (W5.1-1)', () => {
  it('keeps every deliberate repeat scan once; an unknown code adds nothing and goes to the item search', async () => {
    expect(q('counter')).not.toBeNull();
    expect(q('counter-shortcut-bar')?.textContent).toContain('F9');
    await scan('SYN-EM1');
    await scan('SYN-EM1');
    await scan('SYN-EM1');
    await until(() => q('counter-net-payable')?.textContent === '₹354.00');
    expect(q('counter-net-payable')?.textContent).toBe('₹354.00');
    await scan('UNKNOWN-9');
    await until(() => (q('scanner-feedback')?.textContent ?? '').includes('UNKNOWN-9'));
    expect(q('scanner-feedback')?.textContent).toContain('No product matches that barcode - press F2 to look it up');
    expect((q('product-search-input') as HTMLInputElement).value).toBe('UNKNOWN-9');
    expect(document.activeElement).toBe(q('scanner-input'));
    expect(q('counter-net-payable')?.textContent).toBe('₹354.00');
  });

  it('pays and completes by keys, once, then lists the bill; a scan behind the saved bill is not added', async () => {
    post.mockResolvedValue({ data: { saleId: 's-1', invoiceNumber: 'INV/26-27/0001', invoiceDate: '2026-12-24', grandTotal: 118, items: [], subTotal: 118, itemDiscountTotal: 0, invoiceDiscountAmount: 0, taxableTotal: 100, gstTotal: 18 } });
    await scan('SYN-EM1');
    await until(() => q('counter-net-payable')?.textContent === '₹118.00');

    await key('F8', {}, q('scanner-input')!);
    await until(() => !!q('counter-tender-dialog'));
    await key('1', { altKey: true }, q('counter-tender-dialog')!);
    await until(() => q('counter-tender-dialog')?.querySelector('[data-testid="counter-received"]')?.textContent === '₹118.00');

    // a counter key typed inside a payment field does nothing outside the dialog
    const field = q('counter-tender-dialog')!.querySelector('input') as HTMLInputElement;
    field.focus();
    await key('F3', {}, field);
    expect(q('counter-previous-bills')).toBeNull();

    await key('F9', {}, q('counter-tender-dialog')!);
    await key('F9', {}, document.body);
    await until(() => !!box.textContent?.includes('INV/26-27/0001'));
    expect(post).toHaveBeenCalledTimes(1);

    await scan('SYN-EM1');
    await until(() => (q('scanner-feedback')?.textContent ?? '').includes('saved bill is still shown'));
    expect(get.mock.calls.filter(([u, c]) => u === '/product-search' && c?.params?.exact).length).toBe(1);

    await key('Enter', {}, document.body);
    await until(() => q('counter-net-payable')?.textContent === '₹0.00');
    await key('F3', {}, document.body);
    await until(() => !!q('counter-previous-bills'));
    expect(q('counter-previous-list')?.textContent).toContain('INV/26-27/0001');
  });

  it('asks before clearing the bill; Esc keeps it', async () => {
    await scan('SYN-EM1');
    await until(() => q('counter-net-payable')?.textContent === '₹118.00');
    await key('Backspace', { ctrlKey: true }, q('scanner-input')!);
    await until(() => !!q('counter-clear-dialog'));
    await key('Escape', {}, q('counter-clear-dialog')!);
    expect(q('counter-clear-dialog')).toBeNull();
    expect(q('counter-net-payable')?.textContent).toBe('₹118.00');
    await key('Backspace', { ctrlKey: true }, q('scanner-input')!);
    await until(() => !!q('counter-clear-yes'));
    await act(async () => { (q('counter-clear-yes') as HTMLButtonElement).click(); });
    expect(q('counter-net-payable')?.textContent).toBe('₹0.00');
    expect(post).not.toHaveBeenCalled();
  });

  it('P2b: the painter choice sits in the bill summary, not beside the customer search', async () => {
    const before = get.getMockImplementation()!;
    get.mockImplementation((url: string, cfg?: unknown) =>
      url === '/painters' ? Promise.resolve({ data: [{ painterId: 'pa1', name: 'Synthetic painter', isActive: true }] }) : before(url, cfg));
    act(() => root.unmount());
    root = createRoot(box);
    await act(async () => { root.render(<MemoryRouter><POSBillingPage counterMode /></MemoryRouter>); });
    await until(() => !!q('pos-painter'));
    expect(q('counter-payable-bar')!.contains(q('pos-painter'))).toBe(true);
    expect(box.querySelector('.rms-counter-customer [data-testid="pos-painter"]')).toBeNull();
    expect(q('pos-painter')!.textContent).toContain('Synthetic painter');
  });

  it('P5d: F2 opens the Find an item window and Esc returns to the scan box; the bill table shows stock and GST', async () => {
    expect(q('counter-find')!.className).toContain('is-hidden');
    await key('F2', {}, q('scanner-input')!);
    await tick();
    expect(q('counter-find')!.className).not.toContain('is-hidden');
    expect(document.activeElement).toBe(q('product-search-input'));
    await key('Escape', {}, q('product-search-input')!);
    await tick();
    expect(q('counter-find')!.className).toContain('is-hidden');
    expect(document.activeElement).toBe(q('scanner-input'));
    await scan('SYN-EM1');
    await until(() => !!q('stock-v1'));
    expect(q('stock-v1')!.textContent).toBe('10');
    expect(q('cart-line-v1')!.textContent).toContain('18%');
    expect(q('counter-place')).not.toBeNull(); // the shift line (Bills are recorded for ...) sits in the top bar
    // P5d: the customer is chosen in a window (F10) as the item is
    await key('F10', {}, q('scanner-input')!);
    await tick();
    expect(q('counter-customer-window')).not.toBeNull();
    await key('Escape', {}, document.activeElement ?? q('counter-customer-window')!);
    await tick();
    expect(q('counter-customer-window')).toBeNull();
    expect(q('counter-customer')!.textContent).toContain('empty for walk-in');
  });
});
