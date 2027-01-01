// ENH-03 / REQ-01: at the counter, a new customer can be added from the Find a customer window (F10).
//   - with no match, the typed name is offered as a new customer; Save posts to /customers (same endpoint and
//     server checks as the Customers page), puts the new customer on the bill and returns to the scan box;
//   - "+ New customer" with a typed mobile number prefills the mobile; a server refusal (duplicate mobile) is
//     shown in the window and nothing is put on the bill; Esc goes back to the search, a second Esc closes;
//   - other pages that use the customer search without the new option are unchanged.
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
import { CustomerSearchWidget } from '../../components/customers/CustomerSearchWidget';
import { salesService } from '../../services/billing/salesService';

const NEW_CUSTOMER = { id: 'c-new', name: 'Synthetic Ravi', mobileNumber: '9000000001', isActive: true, totalPurchases: 0, createdAt: '2027-01-01T08:00:00Z' };

let box: HTMLDivElement; let root: Root;
const sleep = (ms: number) => act(async () => { await new Promise((r) => setTimeout(r, ms)); });
const waitFor = async (ok: () => boolean) => { for (let i = 0; i < 100 && !ok(); i++) await sleep(20); };
const q = (id: string) => box.querySelector(`[data-testid="${id}"]`) as HTMLElement | null;
const key = async (k: string, target: EventTarget) => {
  await act(async () => { target.dispatchEvent(new KeyboardEvent('keydown', { key: k, bubbles: true, cancelable: true })); });
};
const type = async (input: HTMLInputElement, text: string) => {
  await act(async () => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, text);
    input.dispatchEvent(new Event('input', { bubbles: true }));
  });
};
const click = async (el: HTMLElement) => { await act(async () => { el.click(); }); };
const windowInput = () => box.querySelector('.rms-customer-window input') as HTMLInputElement;
const submitButton = () => Array.from(box.querySelectorAll('.rms-customer-window button')).find((b) => b.textContent === 'Create Customer') as HTMLButtonElement;

beforeEach(async () => {
  sessionStorage.clear(); localStorage.clear(); salesService.startNextBill();
  get.mockReset(); post.mockReset();
  get.mockImplementation((url: string) => {
    if (url === '/customers/c-new') return Promise.resolve({ data: NEW_CUSTOMER });
    return Promise.resolve({ data: [] });
  });
  box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box);
  await act(async () => { root.render(<MemoryRouter><POSBillingPage counterMode /></MemoryRouter>); });
  await sleep(0);
});
afterEach(() => { act(() => root.unmount()); box.remove(); });

describe('counter: new customer from the Find a customer window (ENH-03)', () => {
  it('offers the typed name as a new customer, saves it and puts it on the bill', async () => {
    post.mockResolvedValue({ data: NEW_CUSTOMER });
    await key('F10', q('scanner-input')!);
    await sleep(0);
    await type(windowInput(), 'Synthetic Ravi');
    await waitFor(() => !!q('customer-add-typed'));
    expect(q('customer-add-typed')!.textContent).toBe('Add "Synthetic Ravi" as a new customer');

    await click(q('customer-add-typed')!);
    expect(q('counter-new-customer')).not.toBeNull();
    expect((box.querySelector('#customer-form-name') as HTMLInputElement).value).toBe('Synthetic Ravi');
    await sleep(0);
    expect(document.activeElement).toBe(box.querySelector('#customer-form-mobile'));

    await type(box.querySelector('#customer-form-mobile') as HTMLInputElement, '9000000001');
    await click(submitButton());
    await waitFor(() => !q('counter-customer-window'));

    expect(post).toHaveBeenCalledWith('/customers', { name: 'Synthetic Ravi', mobileNumber: '9000000001', email: undefined, address: undefined });
    expect(q('counter-customer-window')).toBeNull();
    expect(q('counter-customer')!.textContent).toContain('Synthetic Ravi');
    await sleep(0);
    expect(document.activeElement).toBe(q('scanner-input'));
  });

  it('prefills a typed mobile number; a refusal stays in the window; Esc goes back to the search, then closes', async () => {
    post.mockRejectedValue({ response: { data: { error: 'A customer with this mobile number already exists.' } } });
    await key('F10', q('scanner-input')!);
    await sleep(0);
    await type(windowInput(), '90000 00001');
    await waitFor(() => !!q('customer-new'));
    await click(q('customer-new')!);

    expect((box.querySelector('#customer-form-mobile') as HTMLInputElement).value).toBe('9000000001');
    expect((box.querySelector('#customer-form-name') as HTMLInputElement).value).toBe('');
    await type(box.querySelector('#customer-form-name') as HTMLInputElement, 'Synthetic Duplicate');
    await click(submitButton());
    await waitFor(() => (q('counter-new-customer')?.textContent ?? '').includes('already exists'));

    expect(q('counter-new-customer')!.textContent).toContain('A customer with this mobile number already exists.');
    expect(q('counter-customer')!.textContent).toContain('empty for walk-in');

    await key('Escape', box.querySelector('#customer-form-name')!);
    await sleep(0);
    expect(q('counter-new-customer')).toBeNull();
    expect(q('counter-customer-window')).not.toBeNull();
    await key('Escape', windowInput());
    await sleep(0);
    expect(q('counter-customer-window')).toBeNull();
  });

  it('other pages keep the customer search without the new-customer option', async () => {
    const host = document.createElement('div'); document.body.appendChild(host);
    const r = createRoot(host);
    await act(async () => { r.render(<CustomerSearchWidget onSelect={() => {}} />); });
    const input = host.querySelector('input') as HTMLInputElement;
    await type(input, 'Nobody');
    for (let i = 0; i < 30 && !host.textContent?.includes('No customers found'); i++) await sleep(20);
    expect(host.textContent).toContain('No customers found for "Nobody"');
    expect(host.querySelector('[data-testid="customer-new"]')).toBeNull();
    expect(host.querySelector('[data-testid="customer-add-typed"]')).toBeNull();
    act(() => r.unmount()); host.remove();
  });
});
