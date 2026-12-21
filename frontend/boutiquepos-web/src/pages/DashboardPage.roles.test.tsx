// W2 slice 10 (GAP-W1-007): a cashier's dashboard asks only for data a cashier may read.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import DashboardPage from './DashboardPage';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let role = 'Cashier';
const getErrorLogs = vi.fn(() => Promise.resolve([]));
const getAllPos = vi.fn(() => Promise.resolve([]));
vi.mock('../auth/useAuth', () => ({ useAuth: () => ({ user: { role, fullName: 'Demo' } }) }));
vi.mock('../services/reports/reportsService', () => ({ dashboardService: { getSummary: () => new Promise(() => {}) } }));
vi.mock('../services/integrations/monitoringService', () => ({ monitoringService: { getErrorLogs: () => getErrorLogs() } }));
vi.mock('../services/purchaseOrders/purchaseOrderService', () => ({ purchaseOrderService: { getAll: () => getAllPos() } }));

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { getErrorLogs.mockClear(); getAllPos.mockClear(); box = document.createElement('div'); root = createRoot(box); });
afterEach(() => act(() => root.unmount()));

describe('DashboardPage by role (W2 slice 10)', () => {
  it('a cashier does not ask for manager-only data', async () => {
    role = 'Cashier';
    await act(async () => { root.render(<DashboardPage />); });
    expect(getErrorLogs).not.toHaveBeenCalled();
    expect(getAllPos).not.toHaveBeenCalled();
  });

  it('a manager still gets the alert strip data', async () => {
    role = 'StoreManager';
    await act(async () => { root.render(<DashboardPage />); });
    expect(getErrorLogs).toHaveBeenCalled();
    expect(getAllPos).toHaveBeenCalled();
  });
});
