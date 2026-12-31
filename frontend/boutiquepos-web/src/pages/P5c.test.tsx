// P5c (productization): sign-in page, the last four admin pages and the older dialogs in the design package's style,
// rebuilt here. Sign-in: same call and Store ID memory; Enter now signs in; each label is tied to its box.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const post = vi.fn((_url: string, _body: unknown) => Promise.resolve({ data: { token: 't', role: 'Cashier' } }));
const login = vi.fn();
const navigate = vi.fn();
vi.mock('../api/apiClient', () => ({ default: { post: (u: string, b: unknown) => post(u, b) } }));
vi.mock('../auth/useAuth', () => ({ useAuth: () => ({ login }) }));
vi.mock('react-router-dom', async (orig) => ({ ...(await orig<typeof import('react-router-dom')>()), useNavigate: () => navigate }));
import LoginPage from './LoginPage';

const sources = import.meta.glob(['./**/*.tsx', '../components/**/*.tsx', '!./**/*.test.tsx', '!../components/**/*.test.tsx'], {
  query: '?raw', import: 'default', eager: true,
}) as Record<string, string>;
const read = (p: string) => sources[p.startsWith('../') ? p : `./${p}`];

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { localStorage.clear(); box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); post.mockClear(); });
afterEach(() => { act(() => root.unmount()); box.remove(); });
const type = (el: HTMLInputElement, v: string) => {
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, v);
  el.dispatchEvent(new Event('input', { bubbles: true }));
};

describe('P5c', () => {
  it('sign-in: labels name their boxes; submitting the form (Enter) signs in once with the same fields', async () => {
    await act(async () => root.render(<MemoryRouter><LoginPage /></MemoryRouter>));
    const byLabel = (text: string) => box.querySelector(`#${(Array.from(box.querySelectorAll('label')).find((l) => l.textContent === text)!).htmlFor}`) as HTMLInputElement;
    await act(async () => { type(byLabel('Store ID'), 'c4-walkthrough'); type(byLabel('Email'), 'cashier@c4walkthrough.test'); type(byLabel('Password'), 'synthetic'); });
    await act(async () => { box.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })); });
    expect(post).toHaveBeenCalledTimes(1);
    expect(post).toHaveBeenCalledWith('/Auth/login', { email: 'cashier@c4walkthrough.test', password: 'synthetic', tenantSlug: 'c4-walkthrough' });
    expect(localStorage.getItem('tenantSlug')).toBe('c4-walkthrough');
    expect(navigate).toHaveBeenCalledWith('/dashboard');
  });

  it('the last admin pages use the shared page head', () => {
    for (const p of ['openingImport/OpeningImportPage.tsx', 'admin/OrganizationPage.tsx', 'admin/StaffAccessPage.tsx', 'settings/SettingsPage.tsx']) {
      const src = read(p);
      expect(src, p).toContain('className="ui-page rms-page"');
      expect(src, p).toContain('<h1 className="ui-title">');
    }
  });

  it('older dialogs use the shared window backdrop and box', () => {
    for (const p of ['../components/billing/ManagerApprovalDialog.tsx', '../components/billing/VoidSaleDialog.tsx', '../components/customers/CollectCustomerPaymentModal.tsx',
      '../components/suppliers/RecordSupplierPaymentModal.tsx', 'customers/CustomersPage.tsx', 'catalog/ProductsPage.tsx']) {
      const src = read(p);
      expect(src, p).toContain('rms-window-back');
      expect(src, p).toContain('rms-window is-legacy');
      expect(src, p).not.toMatch(/position: 'fixed', inset: 0/);
    }
  });
});
