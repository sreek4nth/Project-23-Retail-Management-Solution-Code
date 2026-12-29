// P1 (productization, 29 Dec 2026): the menu as one list in eight groups that follow the work of a paint shop.
// The idea and the shape come from Aliya's design package (navigation.ts of her candidate); the lines, addresses and
// roles are THIS project's own and are exactly the ones the menu showed before P1 (Sidebar.tsx at 1914f49):
//   who 'all'     = every signed-in role
//   who 'manager' = owner and manager (the old isOwnerOrManager; SuperAdmin counts as owner)
//   who 'owner'   = owner only (the old isOwner: owner-only reports and whole-business screens, GAP-W5-001)
// Hiding a line is no protection: the server checks every call by itself.
import type { IconName } from './ui/Icon';

export type Who = 'all' | 'manager' | 'owner';
export interface NavItem { label: string; to: string; who?: Who; end?: boolean; also?: string[] }
export interface NavSection { title?: string; items: NavItem[] }
export interface NavGroup { id: string; label: string; icon: IconName; to?: string; sections: NavSection[] }

export const NAVIGATION: NavGroup[] = [
  { id: 'overview', label: 'Overview', icon: 'overview', to: '/dashboard', sections: [] },
  { id: 'sales', label: 'Sales & returns', icon: 'sales', sections: [
    { items: [
      { label: 'Counter (full screen)', to: '/counter' },
      { label: 'POS billing', to: '/billing/pos', also: ['/receipts', '/invoices'] },
      { label: 'Estimates', to: '/estimates' },
      { label: 'Deliveries', to: '/deliveries' },
      { label: 'Operation status', to: '/operations' },
    ] },
    { title: 'Returns', items: [
      { label: 'Returns overview', to: '/returns', end: true },
      { label: 'New return', to: '/returns/process' },
      { label: 'Exchange', to: '/returns/exchange' },
      { label: 'Return history', to: '/returns/history' },
    ] },
  ] },
  { id: 'inventory', label: 'Inventory', icon: 'inventory', sections: [
    { title: 'Products', items: [
      { label: 'Products', to: '/catalog/products' },
      { label: 'Categories', to: '/catalog/categories' },
      { label: 'Brands', to: '/catalog/brands' },
      { label: 'Units', to: '/catalog/units' },
      { label: 'Import products', to: '/catalog/import', who: 'manager' },
    ] },
    { title: 'Stock', items: [
      { label: 'Stock overview', to: '/inventory', end: true, who: 'manager' },
      { label: 'Stock by place', to: '/stock/by-place' },
      { label: 'Current stock', to: '/inventory/current-stock' },
      { label: 'Stock ledger', to: '/inventory/ledger', who: 'owner' },
      { label: 'Low stock', to: '/inventory/low-stock' },
      { label: 'Minimum stock', to: '/stock/minimums' },
      { label: 'Damaged stock', to: '/inventory/damaged-stock' },
      { label: 'Valuation', to: '/inventory/valuation', who: 'owner' },
    ] },
    { title: 'Stock work', items: [
      { label: 'Stock transfer', to: '/stock/transfers' },
      { label: 'Stock count', to: '/stock/counts' },
      { label: 'Stock entry', to: '/inventory/stock-entry', who: 'manager' },
      { label: 'Adjustments', to: '/inventory/adjustment', who: 'manager' },
    ] },
  ] },
  { id: 'purchases', label: 'Purchases', icon: 'purchases', sections: [
    { items: [
      { label: 'Purchase orders', to: '/purchase-orders', who: 'manager', also: ['/goods-receipts'] },
      { label: 'Direct purchase', to: '/purchases/direct', who: 'manager' },
      { label: 'Supplier documents', to: '/supplier-documents', who: 'manager' },
    ] },
  ] },
  { id: 'parties', label: 'Customers & suppliers', icon: 'people', sections: [
    { items: [
      { label: 'Customers', to: '/customers' },
      { label: 'Suppliers', to: '/suppliers', who: 'manager' },
      { label: 'Painters & commission', to: '/painters', who: 'manager' },
    ] },
  ] },
  { id: 'accounts', label: 'Accounts & day close', icon: 'accounts', sections: [
    { items: [
      { label: 'My shift', to: '/shifts/mine' },
      { label: 'DayBook', to: '/daybook', who: 'manager' },
      { label: 'Daily reconciliation', to: '/reconciliation/daily', who: 'owner' },
      { label: 'Exceptions', to: '/exceptions', who: 'manager' },
    ] },
  ] },
  { id: 'reports', label: 'Reports', icon: 'reports', sections: [
    { items: [
      { label: 'Business reports', to: '/business-reports', who: 'manager' },
    ] },
    { title: 'Sales', items: [
      { label: 'Sales', to: '/reports/sales', who: 'owner' },
      { label: 'Products', to: '/reports/products', who: 'owner' },
      { label: 'Customers', to: '/reports/customers', who: 'owner' },
      { label: 'Margin', to: '/reports/margin', who: 'owner' },
    ] },
    { title: 'Stock', items: [
      { label: 'Stock levels', to: '/reports/inventory', who: 'owner' },
      { label: 'Stock movement', to: '/reports/stock-movement', who: 'owner' },
      { label: 'Inventory valuation', to: '/reports/inventory-valuation', who: 'owner' },
    ] },
    { title: 'Accounts', items: [
      { label: 'Customer balances', to: '/reports/customer-balances', who: 'owner' },
      { label: 'Supplier payables', to: '/reports/supplier-payables', who: 'owner' },
      { label: 'Tax / HSN', to: '/reports/tax-hsn', who: 'owner' },
    ] },
  ] },
  { id: 'admin', label: 'Administration', icon: 'settings', sections: [
    { items: [
      { label: 'Admin centre', to: '/admin/centre', who: 'manager' },
      { label: 'Settings', to: '/settings' },
    ] },
    { title: 'Shops and staff', items: [
      { label: 'Shops & counters', to: '/admin/organization', who: 'manager' },
      { label: 'Staff access', to: '/admin/staff-access', who: 'owner' },
      { label: 'Opening data import', to: '/admin/opening-import', who: 'owner' },
    ] },
    { title: 'Devices', items: [
      { label: 'Scanners & printers', to: '/admin/devices', who: 'manager' },
      { label: 'Scanner test', to: '/devices/scanner-test' },
      { label: 'Test print', to: '/print/test' },
    ] },
    { title: 'GST', items: [
      { label: 'GST settings', to: '/gst/settings', who: 'manager' },
      { label: 'HSN codes', to: '/gst/hsn', who: 'manager' },
    ] },
    { title: 'Control and support', items: [
      { label: 'Audit log', to: '/audit-log', who: 'owner' },
      { label: 'Backup & diagnostics', to: '/admin/backup', who: 'owner' },
      { label: 'Support access', to: '/admin/support-access', who: 'owner' },
      { label: 'Import / export jobs', to: '/bulk-jobs', who: 'manager' },
    ] },
    { title: 'Connections', items: [
      { label: 'Providers', to: '/integrations', end: true, who: 'manager' },
      { label: 'Imported orders', to: '/integrations/orders', who: 'manager' },
      { label: 'Sync and errors', to: '/integrations/sync-logs', who: 'manager' },
      { label: 'Notifications', to: '/integrations/notifications', who: 'manager' },
    ] },
  ] },
];

const OWNERS = ['BoutiqueOwner', 'SuperAdmin'];
export const allowed = (who: Who | undefined, role: string | undefined) =>
  !who || who === 'all' || OWNERS.includes(role ?? '') || (who === 'manager' && role === 'StoreManager');

/** The groups and lines that this role may open; an empty group is left out. */
export function navigationFor(role: string | undefined): NavGroup[] {
  return NAVIGATION
    .map((g) => ({ ...g, sections: g.sections.map((s) => ({ ...s, items: s.items.filter((i) => allowed(i.who, role)) })).filter((s) => s.items.length > 0) }))
    .filter((g) => g.to || g.sections.length > 0);
}

const inside = (path: string, to: string) => path === to || path.startsWith(`${to}/`);

/** The group of an open page. The longest address wins, so /returns/process is not taken by /returns. */
export function groupOf(path: string, groups: NavGroup[]): string | null {
  let best = { id: null as string | null, length: -1 };
  for (const g of groups) {
    const all = [...(g.to ? [g.to] : []), ...g.sections.flatMap((s) => s.items.flatMap((i) => [i.to, ...(i.also ?? [])]))];
    for (const to of all) if (inside(path, to) && to.length > best.length) best = { id: g.id, length: to.length };
  }
  return best.id;
}
