// W5 slice 2 (W5-02; NR-20): business reports page. The scope (shop / entity / group), the shops covered and the
// date basis are shown with every report; a count opens the posted documents behind it; cost and margin appear only
// when the server says the user may see cost; a cashier gets no reports.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import BusinessReportsPage from './BusinessReportsPage';
import { NO_BRAND } from '../../services/businessReports/businessReportsService';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let role = 'BoutiqueOwner';
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ user: { role } }) }));
const getMyScope = vi.fn();
vi.mock('../../services/organization/organizationService', () => ({ organizationService: { getMyScope: () => getMyScope() } }));
const svc = { summary: vi.fn(), items: vi.fn(), purchases: vi.fn(), stock: vi.fn(), documents: vi.fn() };
vi.mock('../../services/businessReports/businessReportsService', async (orig) => ({
  ...(await orig<typeof import('../../services/businessReports/businessReportsService')>()),
  businessReportsService: new Proxy({}, { get: (_t, k: string) => (...a: unknown[]) => (svc as Record<string, (...x: unknown[]) => unknown>)[k](...a) }),
}));

let box: HTMLDivElement; let root: Root;
beforeEach(() => {
  box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box);
  Object.values(svc).forEach((f) => f.mockReset()); getMyScope.mockReset(); role = 'BoutiqueOwner';
  getMyScope.mockResolvedValue({ data: { allShops: true, shops: [
    { shopId: 'sA', legalEntityId: 'e1', legalEntityName: 'Synthetic Entity One', code: 'A1', name: 'Shop A', capabilities: [] },
    { shopId: 'sB', legalEntityId: 'e1', legalEntityName: 'Synthetic Entity One', code: 'B1', name: 'Shop B', capabilities: [] },
    { shopId: 'sC', legalEntityId: 'e2', legalEntityName: 'Synthetic Entity Two', code: 'C1', name: 'Shop C', capabilities: [] },
  ] } });
});
afterEach(() => { act(() => root.unmount()); box.remove(); });
const flush = async () => { await act(async () => { await new Promise((r) => setTimeout(r, 0)); }); };
const button = (text: string) => Array.from(box.querySelectorAll('button')).find((b) => b.textContent === text) as HTMLButtonElement;
const setSelect = (label: string, v: string) => {
  const el = box.querySelector(`select[aria-label="${label}"]`) as HTMLSelectElement;
  Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')!.set!.call(el, v);
  el.dispatchEvent(new Event('change', { bubbles: true }));
};
const scopeInfo = (over: Record<string, unknown> = {}) => ({
  scope: 'Group', label: 'Whole group', from: '2026-12-01', to: '2026-12-23', onlyYourShops: false, costShown: true,
  dateBasis: 'Sales by invoice date; returns by return date (India time); purchases by the supplier\'s bill date.',
  notes: ['Each record counts once, in its own shop; shop totals add up to the entity and the group.'],
  shops: [{ shopId: 'sA', code: 'A1', name: 'Shop A', legalEntityId: 'e1', entityName: 'E1', isMain: true }, { shopId: 'sB', code: 'B1', name: 'Shop B', legalEntityId: 'e1', entityName: 'E1', isMain: false }],
  ...over,
});
const row = (period: string, start: string, end: string, bills: number) => ({
  period, start, end, bills, salesTaxable: 1000 * bills, salesGst: 180 * bills, salesTotal: 1180 * bills, returns: 0, returnsTaxable: 0,
  returnsRefund: 0, netTaxable: 1000 * bills, purchaseBills: 0, purchaseSubTotal: 0, purchaseTax: 0, purchaseTotal: 0,
});
const render = async () => { await act(async () => { root.render(<MemoryRouter><BusinessReportsPage /></MemoryRouter>); }); await flush(); };

describe('Business reports (W5 slice 2)', () => {
  it('shows the whole-group summary with its shops and date basis, and opens the bills of one day', async () => {
    svc.summary.mockResolvedValue({ scopeInfo: scopeInfo(), period: 'day', rows: [row('2026-12-22', '2026-12-22', '2026-12-22', 2)], total: row('Total', '2026-12-01', '2026-12-23', 2) });
    svc.documents.mockResolvedValue({ scopeInfo: scopeInfo({ dateBasis: 'Posted bills by invoice date; voided bills left out.' }), kind: 'sales', page: 1, pageSize: 50, totalCount: 1,
      rows: [{ kind: 'sale', id: 'sale-1', number: 'INV/26-27/0021', date: '2026-12-22', shopId: 'sA', party: 'Synthetic customer', taxable: 1000, tax: 180, total: 1180 }] });
    await render();
    await act(async () => { button('Show').click(); });
    await flush();
    expect(svc.summary.mock.calls[0][0]).toMatchObject({ scope: 'Group' });
    expect(svc.summary.mock.calls[0][1]).toBe('day');
    const info = box.querySelector('[data-testid="scope-info"]')!.textContent!;
    expect(info).toContain('Whole group');
    expect(info).toContain('A1 (main), B1');
    expect(info).toContain('Sales by invoice date');
    const counts = Array.from(box.querySelectorAll('tbody button')).filter((b) => b.textContent === '2');
    await act(async () => { (counts[0] as HTMLButtonElement).click(); });
    await flush();
    expect(svc.documents.mock.calls[0][1]).toMatchObject({ kind: 'sales', from: '2026-12-22', to: '2026-12-22' });
    const link = box.querySelector('section[aria-label="Documents"] a') as HTMLAnchorElement;
    expect(link.textContent).toBe('INV/26-27/0021');
    expect(link.getAttribute('href')).toBe('/invoices/sale-1');
  });

  it('needs a shop before a shop report and sends only that shop', async () => {
    svc.summary.mockResolvedValue({ scopeInfo: scopeInfo({ scope: 'Shop', label: 'Shop B1 · Shop B' }), period: 'day', rows: [], total: row('Total', '2026-12-01', '2026-12-23', 0) });
    await render();
    await act(async () => { setSelect('Scope', 'Shop'); });
    expect(button('Show').disabled).toBe(true);
    await act(async () => { setSelect('Shop', 'sB'); });
    await act(async () => { button('Show').click(); });
    await flush();
    expect(svc.summary.mock.calls[0][0]).toMatchObject({ scope: 'Shop', shopId: 'sB' });
    expect(svc.summary.mock.calls[0][0].legalEntityId).toBeUndefined();
    expect(box.textContent).toContain('No posted records in this period.');
  });

  it('clears the shown report when the scope changes, so old figures are never read as the new scope (W5-7)', async () => {
    svc.summary.mockResolvedValue({ scopeInfo: scopeInfo(), period: 'day', rows: [row('2026-12-22', '2026-12-22', '2026-12-22', 2)], total: row('Total', '2026-12-01', '2026-12-23', 2) });
    await render();
    await act(async () => { button('Show').click(); });
    await flush();
    expect(box.querySelector('[data-testid="scope-info"]')!.textContent).toContain('Whole group');
    await act(async () => { setSelect('Scope', 'Shop'); });
    expect(box.querySelector('[data-testid="scope-info"]')).toBeNull();
  });

  it('shows margin only when cost may be seen; the "no brand" row opens bills without a brand', async () => {
    const brandRow = (key: string | null, name: string) => ({ key, name, code: null, bills: 2, soldQuantity: 3, returnedQuantity: 1, netQuantity: 2, soldTaxable: 1500, returnedTaxable: 500, netTaxable: 1000, netCost: 800, margin: 200, marginPercent: 20, linesWithoutCost: 0 });
    svc.items.mockResolvedValue({ scopeInfo: scopeInfo(), dimension: 'brand', sortBy: 'value', top: 50, totalRows: 2, rows: [brandRow('b1', 'Synthetic Brand X'), brandRow(null, '(no brand)')], total: brandRow(null, 'Total') });
    svc.documents.mockResolvedValue({ scopeInfo: scopeInfo(), kind: 'sales', page: 1, pageSize: 50, totalCount: 0, rows: [] });
    await render();
    await act(async () => { button('By brand').click(); });
    await act(async () => { button('Show').click(); });
    await flush();
    expect(svc.items.mock.calls[0].slice(1)).toEqual(['brand', 'value', 50]);
    expect(box.textContent).toContain('Margin %');
    expect(box.textContent).toContain('20%');
    const noBrandBills = Array.from(box.querySelectorAll('tbody tr')).find((tr) => tr.textContent?.startsWith('(no brand)'))!.querySelector('button') as HTMLButtonElement;
    await act(async () => { noBrandBills.click(); });
    await flush();
    expect(svc.documents.mock.calls[0][1]).toMatchObject({ kind: 'sales', brandId: NO_BRAND });

    // A manager without cost access: no cost columns and no "Margin" ranking.
    role = 'StoreManager';
    svc.items.mockResolvedValue({ scopeInfo: scopeInfo({ costShown: false, onlyYourShops: true }), dimension: 'brand', sortBy: 'value', top: 50, totalRows: 1, rows: [{ ...brandRow('b1', 'Synthetic Brand X'), netCost: null, margin: null, marginPercent: null }], total: { ...brandRow(null, 'Total'), netCost: null, margin: null, marginPercent: null } });
    await render();
    await act(async () => { button('Show').click(); });
    await flush();
    expect(box.textContent).not.toContain('Margin %');
    expect(box.textContent).toContain('Only the shops you are granted are included.');
    const options = Array.from((box.querySelector('select[aria-label="Rank by"]') as HTMLSelectElement).options).map((o) => o.value);
    expect(options).not.toContain('margin');   // the server also refuses it without cost access
  });

  it('a cashier gets no reports', async () => {
    role = 'Cashier';
    await render();
    expect(box.textContent).toContain('Reports are for an owner or a manager.');
    expect(getMyScope).not.toHaveBeenCalled();
  });
});
