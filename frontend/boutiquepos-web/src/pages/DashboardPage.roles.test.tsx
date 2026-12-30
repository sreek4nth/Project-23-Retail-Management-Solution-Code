// W2 slice 10 (GAP-W1-007): a cashier's dashboard asks only for data a cashier may read.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import DashboardPage from './DashboardPage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let role = 'Cashier';
const getErrorLogs = vi.fn(() => Promise.resolve([]));
const getAllPos = vi.fn(() => Promise.resolve([]));
vi.mock('../auth/useAuth', () => ({ useAuth: () => ({ user: { role, fullName: 'Demo' } }) }));
vi.mock('../services/reports/reportsService', () => ({ dashboardService: { getSummary: () => new Promise(() => {}) } }));
vi.mock('../services/integrations/monitoringService', () => ({ monitoringService: { getErrorLogs: () => getErrorLogs() } }));
const listDocs = vi.fn(() => Promise.resolve({ items: [], totalCount: 0 }));
vi.mock('../services/purchasing/supplierDocumentService', () => ({ supplierDocumentService: { list: () => listDocs() } }));
vi.mock('../services/purchaseOrders/purchaseOrderService', () => ({ purchaseOrderService: { getAll: () => getAllPos() } }));
// W5 slice 5: owners and managers also get the scoped business figures.
const summary = vi.fn(() => new Promise(() => {}));
vi.mock('../services/businessReports/businessReportsService', async (orig) => ({
  ...(await orig<typeof import('../services/businessReports/businessReportsService')>()),
  businessReportsService: { summary: () => summary(), items: () => new Promise(() => {}) },
}));

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { listDocs.mockClear(); getErrorLogs.mockClear(); getAllPos.mockClear(); summary.mockClear(); box = document.createElement('div'); root = createRoot(box); });
afterEach(() => act(() => root.unmount()));

describe('DashboardPage by role (W2 slice 10)', () => {
  it('a cashier does not ask for manager-only data', async () => {
    role = 'Cashier';
    await act(async () => { root.render(<MemoryRouter><DashboardPage /></MemoryRouter>); });
    expect(getErrorLogs).not.toHaveBeenCalled();
    expect(getAllPos).not.toHaveBeenCalled();
    expect(summary).not.toHaveBeenCalled();
    expect(listDocs).not.toHaveBeenCalled(); // P4: supplier bills to check are manager data
  });

  it('a manager still gets the alert strip data', async () => {
    role = 'StoreManager';
    await act(async () => { root.render(<MemoryRouter><DashboardPage /></MemoryRouter>); });
    expect(getErrorLogs).toHaveBeenCalled();
    expect(getAllPos).toHaveBeenCalled();
    expect(summary).toHaveBeenCalled();
    expect(listDocs).toHaveBeenCalled();
  });
});
