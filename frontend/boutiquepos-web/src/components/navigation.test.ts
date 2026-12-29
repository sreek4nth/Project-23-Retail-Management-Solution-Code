// P1 (productization): the new menu reaches every page that the old menu reached (Sidebar.tsx at 1914f49), for the
// same roles and no more, every line is a real page, and the open page opens its own group.
import { describe, expect, it } from 'vitest';
import { groupOf, NAVIGATION, navigationFor } from './navigation';

const routes = Object.values(import.meta.glob('../routes/AppRoutes.tsx', { query: '?raw', import: 'default', eager: true }) as Record<string, string>)[0];
const lines = (role: string) => navigationFor(role).flatMap((g) => [...(g.to ? [g.to] : []), ...g.sections.flatMap((s) => s.items.map((i) => i.to))]);

// The menu before P1, by role (taken line by line from the old Sidebar.tsx).
const EVERYONE = ['/dashboard', '/catalog/categories', '/catalog/brands', '/catalog/units', '/catalog/products', '/billing/pos', '/counter',
  '/devices/scanner-test', '/estimates', '/shifts/mine', '/operations', '/inventory/current-stock', '/inventory/low-stock', '/stock/by-place',
  '/deliveries', '/stock/transfers', '/stock/counts', '/stock/minimums', '/inventory/damaged-stock', '/customers', '/returns', '/returns/process',
  '/returns/exchange', '/returns/history', '/settings', '/print/test'];
const MANAGER = ['/catalog/import', '/inventory', '/inventory/stock-entry', '/inventory/adjustment', '/suppliers', '/purchase-orders',
  '/purchases/direct', '/supplier-documents', '/integrations', '/integrations/orders', '/integrations/sync-logs', '/integrations/notifications',
  '/daybook', '/exceptions', '/painters', '/business-reports', '/bulk-jobs', '/gst/settings', '/gst/hsn', '/admin/centre', '/admin/devices',
  '/admin/organization'];
const OWNER = ['/inventory/ledger', '/inventory/valuation', '/reports/sales', '/reports/inventory', '/reports/stock-movement', '/reports/products',
  '/reports/customers', '/reports/margin', '/reports/tax-hsn', '/reports/customer-balances', '/reports/supplier-payables',
  '/reports/inventory-valuation', '/reconciliation/daily', '/admin/staff-access', '/admin/support-access', '/admin/backup',
  '/admin/opening-import', '/audit-log'];

describe('navigation (P1)', () => {
  it('has the eight groups', () => {
    expect(NAVIGATION.map((g) => g.label)).toEqual(['Overview', 'Sales & returns', 'Inventory', 'Purchases', 'Customers & suppliers',
      'Accounts & day close', 'Reports', 'Administration']);
  });

  it('shows each role exactly the lines it had before, no more and no fewer', () => {
    expect(lines('Cashier').sort()).toEqual([...EVERYONE].sort());
    expect(lines('StoreManager').sort()).toEqual([...EVERYONE, ...MANAGER].sort());
    expect(lines('BoutiqueOwner').sort()).toEqual([...EVERYONE, ...MANAGER, ...OWNER].sort());
    expect(lines('SuperAdmin').sort()).toEqual(lines('BoutiqueOwner').sort());
    expect(new Set(lines('BoutiqueOwner')).size).toBe(lines('BoutiqueOwner').length);
  });

  it('leaves out a group that has no line for the role', () => {
    expect(navigationFor('Cashier').map((g) => g.id)).toEqual(['overview', 'sales', 'inventory', 'parties', 'accounts', 'admin']);
    expect(navigationFor('StoreManager').map((g) => g.id)).toContain('purchases');
  });

  it('every line is a real page', () => {
    for (const to of lines('BoutiqueOwner')) expect(routes).toContain(`path="${to}"`);
  });

  it('finds the group of a page and of the pages below it', () => {
    const all = navigationFor('BoutiqueOwner');
    expect(groupOf('/returns/process', all)).toBe('sales');
    expect(groupOf('/reports/customers', all)).toBe('reports');
    expect(groupOf('/customers/42', all)).toBe('parties');
    expect(groupOf('/goods-receipts/7', all)).toBe('purchases');
    expect(groupOf('/catalog/products/p1/variants', all)).toBe('inventory');
    expect(groupOf('/unknown', all)).toBeNull();
  });
});
