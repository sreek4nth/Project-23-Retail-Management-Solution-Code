// W2 slice 10 (GAP-W1-007; check W1-04): the menu shows only what the server allows the role.
// Manager-only on the server: catalog import, inventory dashboard (valuation), stock entry,
// adjustments, ledger, valuation. Owner-only: reports, staff access, support access.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import Sidebar from './Sidebar';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let role = 'Cashier';
vi.mock('../auth/useAuth', () => ({ useAuth: () => ({ user: { role } }) }));

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { box = document.createElement('div'); root = createRoot(box); });
afterEach(() => act(() => root.unmount()));

const links = () => Array.from(box.querySelectorAll('a')).map((a) => a.getAttribute('href'));
const managerOnly = ['/catalog/import', '/inventory', '/inventory/stock-entry', '/inventory/adjustment', '/admin/centre', '/admin/devices'];
// W5.1-0a (GAP-W5-001): whole-business screens (no shop on their records) are for users who see every shop.
const wholeBusinessOnly = ['/inventory/ledger', '/inventory/valuation', '/reconciliation/daily', '/audit-log'];

async function show(r: string) {
  role = r;
  await act(async () => { root.render(<MemoryRouter><Sidebar /></MemoryRouter>); });
}

describe('Sidebar by role (W2 slice 10)', () => {
  it('a cashier sees selling and stock-by-place items but not manager-only or owner-only ones', async () => {
    await show('Cashier');
    for (const path of [...managerOnly, ...wholeBusinessOnly]) expect(links()).not.toContain(path);
    expect(links()).not.toContain('/reports/sales');
    expect(links()).not.toContain('/admin/staff-access');
    for (const path of ['/billing/pos', '/estimates', '/operations', '/inventory/current-stock', '/stock/by-place', '/returns/process']) {
      expect(links()).toContain(path);
    }
  });

  it('a manager sees the manager items but not owner-only reports', async () => {
    await show('StoreManager');
    for (const path of managerOnly) expect(links()).toContain(path);
    for (const path of wholeBusinessOnly) expect(links()).not.toContain(path);
    expect(links()).not.toContain('/reports/sales');
  });

  it('the owner sees everything, reports included', async () => {
    await show('BoutiqueOwner');
    for (const path of [...managerOnly, ...wholeBusinessOnly, '/reports/sales', '/admin/staff-access']) expect(links()).toContain(path);
  });
});
