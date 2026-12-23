// W5 slice 5 (W5-05): owner / manager dashboard figures come from the scoped business reports (posted records), show
// the scope and date basis, open the matching report, and show empty and failure states.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import OwnerDashboard, { reportLink } from './OwnerDashboard';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../../shop/ShopContext', () => ({ useShop: () => ({ currentShop: { shopId: 'sA', code: 'A1', name: 'Shop A' } }) }));
const svc = { summary: vi.fn(), items: vi.fn() };
vi.mock('../../services/businessReports/businessReportsService', async (orig) => ({
  ...(await orig<typeof import('../../services/businessReports/businessReportsService')>()),
  businessReportsService: { summary: (...a: unknown[]) => svc.summary(...a), items: (...a: unknown[]) => svc.items(...a) },
}));

const info = (over: Record<string, unknown> = {}) => ({
  scope: 'Group', label: 'Whole group', from: '2026-12-01', to: '2026-12-23', onlyYourShops: false, costShown: true,
  dateBasis: 'Sales by invoice date; returns by return date (India time); purchases by the supplier\'s bill date.', notes: [],
  shops: [{ shopId: 'sA', code: 'A1', name: 'Shop A', legalEntityId: 'e1', entityName: 'E1', isMain: true }, { shopId: 'sB', code: 'B1', name: 'Shop B', legalEntityId: 'e1', entityName: 'E1', isMain: false }],
  ...over,
});
const total = (bills: number, taxable: number, returns = 0, returnsTaxable = 0, purchases = 0) => ({
  period: 'Total', start: '2026-12-01', end: '2026-12-23', bills, salesTaxable: taxable, salesGst: taxable * 0.18, salesTotal: taxable * 1.18,
  returns, returnsTaxable, returnsRefund: returnsTaxable * 1.18, netTaxable: taxable - returnsTaxable, purchaseBills: purchases ? 1 : 0,
  purchaseSubTotal: purchases, purchaseTax: 0, purchaseTotal: purchases,
});

let box: HTMLDivElement; let root: Root;
beforeEach(() => { box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); svc.summary.mockReset(); svc.items.mockReset(); });
afterEach(() => { act(() => root.unmount()); box.remove(); });
const flush = async () => { await act(async () => { await new Promise((r) => setTimeout(r, 0)); }); };
const render = async () => { await act(async () => { root.render(<MemoryRouter><OwnerDashboard /></MemoryRouter>); }); await flush(); };

describe('Owner dashboard (W5 slice 5)', () => {
  it('shows today and this month from the scoped reports, with the scope, and each figure opens its report', async () => {
    svc.summary.mockImplementation((_p: unknown, period: string) => Promise.resolve(period === 'day'
      ? { scopeInfo: info(), period: 'day', rows: [], total: total(2, 1100) }
      : { scopeInfo: info(), period: 'month', rows: [], total: total(10, 9000, 1, 500, 1180) }));
    svc.items.mockResolvedValue({ scopeInfo: info(), dimension: 'product', sortBy: 'value', top: 5, totalRows: 1, total: {},
      rows: [{ key: 'p1', name: 'Synthetic emulsion', code: 'SYN-1', bills: 4, soldQuantity: 6, returnedQuantity: 1, netQuantity: 5, soldTaxable: 3000, returnedTaxable: 500, netTaxable: 2500, netCost: null, margin: null, marginPercent: null, linesWithoutCost: 0 }] });
    await render();
    expect(svc.summary.mock.calls[0][0]).toMatchObject({ scope: 'Group' });
    expect(svc.items.mock.calls[0].slice(1)).toEqual(['product', 'value', 5]);
    expect(box.querySelector('[data-testid="kpi-today-sales"]')!.textContent).toContain('₹1,100.00');
    expect(box.querySelector('[data-testid="kpi-month-net"]')!.textContent).toContain('₹8,500.00');
    expect(box.querySelector('[data-testid="kpi-month-purchases"]')!.textContent).toContain('₹1,180.00');
    expect(box.querySelector('[data-testid="dashboard-scope"]')!.textContent).toContain('A1, B1');
    expect(box.querySelector('[data-testid="dashboard-scope"]')!.textContent).toContain('posted records only');
    const href = box.querySelector('[data-testid="kpi-month-sales"]')!.getAttribute('href')!;
    expect(href).toContain('/business-reports?');
    expect(href).toContain('tab=summary');
    expect(href).toContain('period=month');
    expect(box.textContent).toContain('Synthetic emulsion');

    // This shop only: the requests carry the shop.
    const shopBtn = Array.from(box.querySelectorAll('button')).find((b) => b.textContent?.startsWith('This shop')) as HTMLButtonElement;
    await act(async () => { shopBtn.click(); });
    await flush();
    expect(svc.summary.mock.calls.at(-1)![0]).toMatchObject({ scope: 'Shop', shopId: 'sA' });
    expect(box.querySelector('[data-testid="kpi-today-sales"]')!.getAttribute('href')).toContain('shopId=sA');
  });

  it('says so when nothing is posted yet, and offers a retry when the figures fail', async () => {
    svc.summary.mockResolvedValue({ scopeInfo: info(), period: 'day', rows: [], total: total(0, 0) });
    svc.items.mockResolvedValue({ scopeInfo: info(), dimension: 'product', sortBy: 'value', top: 5, totalRows: 0, rows: [], total: {} });
    await render();
    expect(box.querySelector('[data-testid="dashboard-empty-today"]')).not.toBeNull();
    expect(box.querySelector('[data-testid="dashboard-empty-top"]')).not.toBeNull();

    svc.summary.mockRejectedValueOnce({});
    await act(async () => { root.render(<MemoryRouter><OwnerDashboard key="again" /></MemoryRouter>); });
    await flush();
    expect(box.querySelector('[role="alert"]')!.textContent).toContain('could not be loaded');
    const retry = Array.from(box.querySelectorAll('button')).find((b) => b.textContent === 'Try again') as HTMLButtonElement;
    await act(async () => { retry.click(); });
    await flush();
    expect(box.querySelector('[role="alert"]')).toBeNull();
  });

  it('builds report links with the same scope and dates', () => {
    expect(reportLink({ scope: 'Shop', shopId: 's1', from: '2026-12-01', to: '2026-12-23' }, 'movers'))
      .toBe('/business-reports?tab=movers&scope=Shop&from=2026-12-01&to=2026-12-23&shopId=s1');
  });
});
