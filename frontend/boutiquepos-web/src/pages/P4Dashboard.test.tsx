// P4 (productization): the dashboard in the design-package layout, rebuilt here. "Needs attention" lists only the
// work it watches, each line opening the page where it is done, and an empty box names what it checked.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import DashboardPage from './DashboardPage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let role = 'StoreManager';
let lowStock = 3;
let submitted: unknown[] = [{}, {}];
let counts: Record<string, number> = { Received: 1, ReviewRequired: 2, Posted: 9 };
vi.mock('../auth/useAuth', () => ({ useAuth: () => ({ user: { role, fullName: 'Synthetic Manager' } }) }));
vi.mock('../services/reports/reportsService', () => ({ dashboardService: { getSummary: () => Promise.resolve({
  lowStockAlertCount: lowStock, totalActiveProducts: 10, totalActiveCustomers: 4, todaySales: 0, todayInvoiceCount: 0, weekSales: 0, weekInvoiceCount: 0,
  monthSales: 0, monthInvoiceCount: 0, monthReturnValue: 0, monthReturnCount: 0, monthNetSales: 0 }) } }));
vi.mock('../services/integrations/monitoringService', () => ({ monitoringService: { getErrorLogs: () => Promise.resolve([]) } }));
vi.mock('../services/purchaseOrders/purchaseOrderService', () => ({ purchaseOrderService: { getAll: () => Promise.resolve(submitted) } }));
vi.mock('../services/purchasing/supplierDocumentService', () => ({ supplierDocumentService: { list: () => Promise.resolve({ items: [], totalCount: 0, statusCounts: counts }) } }));
vi.mock('../components/dashboard/OwnerDashboard', () => ({ default: () => null }));
vi.mock('../components/dashboard/BackupWarning', () => ({ default: () => null }));

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { box = document.createElement('div'); root = createRoot(box); });
afterEach(() => act(() => root.unmount()));
const show = async () => {
  await act(async () => root.render(<MemoryRouter><DashboardPage /></MemoryRouter>));
  await act(async () => { await new Promise((r) => setTimeout(r, 0)); });
};
const attention = () => box.querySelector('[data-testid="needs-attention"]')!;

describe('P4 dashboard', () => {
  it('head offers My shift and Open counter; Needs attention links each waiting job to its page', async () => {
    role = 'StoreManager'; lowStock = 3; submitted = [{}, {}]; counts = { Received: 1, ReviewRequired: 2, Posted: 9 };
    await show();
    expect(box.querySelector('.ui-head a[href="/counter"]')!.textContent).toBe('Open counter');
    expect(box.querySelector('.ui-head a[href="/shifts/mine"]')).not.toBeNull();
    const lines = Array.from(attention().querySelectorAll('a.ui-todo')).map((a) => [a.textContent?.trim(), a.getAttribute('href')]);
    expect(lines).toEqual([
      ['3 products running low on stock.', '/inventory/low-stock'],
      ['2 purchase orders awaiting approval.', '/purchase-orders'],
      ['3 supplier bills to check.', '/supplier-documents'],
    ]);
  });

  it('nothing waiting: says so and names what it checked', async () => {
    role = 'StoreManager'; lowStock = 0; submitted = []; counts = { Posted: 9 };
    await show();
    expect(attention().textContent).toContain('Nothing waiting.');
    expect(attention().textContent).toContain('Checks: low stock, purchase orders to approve, supplier bills to check and sync errors.');
  });

  it('a cashier\'s box checks low stock only', async () => {
    role = 'Cashier'; lowStock = 0;
    await show();
    expect(attention().textContent).toContain('Checks: low stock.');
    expect(box.textContent).toContain("Today's sales");
  });
});
