// Phase 8 — added Suppliers section (🏭 All Suppliers link → /suppliers)
// Phase 9 — added Purchasing section (🧾 Purchase Orders link → /purchase-orders)
// Phase 10 — added Integrations section (🔌 Providers, 📦 Imported Orders, 📊 Sync & Errors, 💬 Notifications)
// Phase 10 UI/UX — updated to use BoutiquePOS design tokens (--rs-*) instead of
// hardcoded colors. No links, routes, or role-gating logic changed.
// Version bumped to v1.0 · Phase 10

import { NavLink } from 'react-router-dom';
import { useAuth } from '../auth/useAuth';

export default function Sidebar() {
  const { user } = useAuth();

  const isOwnerOrManager =
    user?.role === 'BoutiqueOwner' ||
    user?.role === 'StoreManager' ||
    user?.role === 'SuperAdmin';

  // C4 follow-up: ReportsController is [Authorize(Policy = PolicyNames.RequireOwner)]
  // at the class level (BoutiqueOwner/SuperAdmin only - StoreManager does NOT
  // satisfy RequireOwner, see Program.cs policy registrations). Every link
  // under Reports below was previously shown to every role including Cashier,
  // so a StoreManager or Cashier clicking any of them got a 403 - the same
  // class of bug NEW-6 fixed for the dashboard. Gated correctly here instead.
  const isOwner =
    user?.role === 'BoutiqueOwner' ||
    user?.role === 'SuperAdmin';

  const getLinkStyle = (isActive: boolean): React.CSSProperties => ({
    display: 'block',
    padding: '8px 12px',
    borderRadius: 'var(--rs-radius)',
    textDecoration: 'none',
    fontSize: '14px',
    color: isActive ? 'var(--rs-primary)' : 'var(--rs-neutral-600)',
    backgroundColor: isActive ? 'var(--rs-primary-tint)' : 'transparent',
    fontWeight: isActive ? '500' : 'normal',
    marginBottom: '2px',
  });

  const sectionLabel = (marginTop = '16px'): React.CSSProperties => ({
    fontSize: '11px',
    fontWeight: '600',
    color: 'var(--rs-neutral-600)',
    textTransform: 'uppercase',
    padding: '0 12px',
    margin: `${marginTop} 0 8px 0`,
  });

  return (
    <div
      style={{
        display: 'flex',
        flexDirection: 'column',
        height: '100%',
        width: '256px',
        backgroundColor: 'var(--rs-white)',
      }}
    >
      {/* Brand */}
      <div style={{ padding: '20px 24px', borderBottom: '1px solid var(--rs-neutral-300)' }}>
        <h1 style={{ fontSize: '18px', fontWeight: 'bold', color: 'var(--rs-primary)', margin: 0 }}>
                    Retail Management
        </h1>
        <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '4px 0 0 0' }}>
         Solution
        </p>
      </div>

      {/* Nav */}
            <nav aria-label="Main menu" style={{ flex: 1, padding: '16px', overflowY: 'auto' }}>
        <p style={sectionLabel('0')}>Dashboard</p>
        <NavLink to="/dashboard" style={({ isActive }) => getLinkStyle(isActive)}>
          📊 Overview
        </NavLink>

        <p style={sectionLabel()}>Product Master</p>
        <NavLink to="/catalog/categories" style={({ isActive }) => getLinkStyle(isActive)}>
          🏷️ Categories
        </NavLink>
        <NavLink to="/catalog/brands" style={({ isActive }) => getLinkStyle(isActive)}>
          🎯 Brands
        </NavLink>
        <NavLink to="/catalog/units" style={({ isActive }) => getLinkStyle(isActive)}>
          📏 Units
        </NavLink>
        <NavLink to="/catalog/products" style={({ isActive }) => getLinkStyle(isActive)}>
          📦 Products
        </NavLink>
        {/* W2 slice 10 (GAP-W1-007): the import API is manager-only, so the menu is too. */}
        {isOwnerOrManager && (
          <NavLink to="/catalog/import" style={({ isActive }) => getLinkStyle(isActive)}>
            Import Catalog
          </NavLink>
        )}

        <p style={sectionLabel()}>Billing</p>
        <NavLink to="/billing/pos" style={({ isActive }) => getLinkStyle(isActive)}>
          🧾 POS Billing
        </NavLink>
        {/* W5.1-1: the same billing as a full-screen keyboard counter */}
        <NavLink to="/counter" style={({ isActive }) => getLinkStyle(isActive)}>
          ⌨️ Counter (full screen)
        </NavLink>
        {/* W5.1-2a: scanner test - nothing is added to a bill */}
        <NavLink to="/devices/scanner-test" style={({ isActive }) => getLinkStyle(isActive)}>
          🔎 Scanner test
        </NavLink>
        {/* W2 slice 6a: estimates */}
        <NavLink to="/estimates" style={({ isActive }) => getLinkStyle(isActive)}>
          📝 Estimates
        </NavLink>
        <NavLink to="/shifts/mine" style={({ isActive }) => getLinkStyle(isActive)}>
          🕐 My Shift
        </NavLink>
        {/* W2 slice 7: operation status */}
        <NavLink to="/operations" style={({ isActive }) => getLinkStyle(isActive)}>
          🔎 Operation status
        </NavLink>

        <p style={sectionLabel()}>Inventory</p>
        {/* W2 slice 10 (GAP-W1-007): manager-only on the server */}
        {isOwnerOrManager && (
          <NavLink to="/inventory" end style={({ isActive }) => getLinkStyle(isActive)}>
            📋 Dashboard
          </NavLink>
        )}
        <NavLink to="/inventory/current-stock" style={({ isActive }) => getLinkStyle(isActive)}>
          🗂️ Current Stock
        </NavLink>
        {/* W2 slice 10 (GAP-W1-007): manager-only on the server */}
        {isOwnerOrManager && (
          <NavLink to="/inventory/stock-entry" style={({ isActive }) => getLinkStyle(isActive)}>
            ➕ Stock Entry
          </NavLink>
        )}
        {/* W2 slice 10 (GAP-W1-007): manager-only on the server */}
        {isOwnerOrManager && (
          <NavLink to="/inventory/adjustment" style={({ isActive }) => getLinkStyle(isActive)}>
            ⚖️ Adjustments
          </NavLink>
        )}
        {/* W5.1-0a (GAP-W5-001): the C4 ledger covers every shop; the server allows only users who see every shop */}
        {isOwner && (
          <NavLink to="/inventory/ledger" style={({ isActive }) => getLinkStyle(isActive)}>
            📒 Ledger
          </NavLink>
        )}
        <NavLink to="/inventory/low-stock" style={({ isActive }) => getLinkStyle(isActive)}>
          ⚠️ Low Stock
        </NavLink>
        {/* W2 slice 8a/8b: stock by place and stock transfers */}
        <NavLink to="/stock/by-place" style={({ isActive }) => getLinkStyle(isActive)}>
          🏬 Stock by place
        </NavLink>
        {/* W4 slice 6: deliveries between shops (every role; the server limits by shop) */}
        <NavLink to="/deliveries" style={({ isActive }) => getLinkStyle(isActive)}>
          🚚 Deliveries
        </NavLink>
        <NavLink to="/stock/transfers" style={({ isActive }) => getLinkStyle(isActive)}>
          🔁 Stock transfer
        </NavLink>
        {/* W2 slice 8c: stock count and minimum stock */}
        <NavLink to="/stock/counts" style={({ isActive }) => getLinkStyle(isActive)}>
          🧮 Stock count
        </NavLink>
        <NavLink to="/stock/minimums" style={({ isActive }) => getLinkStyle(isActive)}>
          📉 Minimum stock
        </NavLink>
        {/* W5.1-0a (GAP-W5-001): whole-business stock at cost; the server allows only users who see every shop and cost */}
        {isOwner && (
          <NavLink to="/inventory/valuation" style={({ isActive }) => getLinkStyle(isActive)}>
            💰 Valuation
          </NavLink>
        )}
        <NavLink to="/inventory/damaged-stock" style={({ isActive }) => getLinkStyle(isActive)}>
          🧯 Damaged Stock
        </NavLink>

        <p style={sectionLabel()}>Customers</p>
        <NavLink to="/customers" style={({ isActive }) => getLinkStyle(isActive)}>
          👥 All Customers
        </NavLink>

        {/* Phase 8 — Supplier Management */}
        {isOwnerOrManager && (
          <>
            <p style={sectionLabel()}>Suppliers</p>
            <NavLink to="/suppliers" style={({ isActive }) => getLinkStyle(isActive)}>
              🏭 All Suppliers
            </NavLink>
          </>
        )}

        {/* Phase 9 — Purchase Orders */}
        {isOwnerOrManager && (
          <>
            <p style={sectionLabel()}>Purchasing</p>
            <NavLink to="/purchase-orders" style={({ isActive }) => getLinkStyle(isActive)}>
              🧾 Purchase Orders
            </NavLink>
            {/* W3 slice 2: goods bought and billed together */}
            <NavLink to="/purchases/direct" style={({ isActive }) => getLinkStyle(isActive)}>
              🛒 Direct purchase
            </NavLink>
            {/* W3 slice 5: supplier bills taken in as files, checked by a person */}
            <NavLink to="/supplier-documents" style={({ isActive }) => getLinkStyle(isActive)}>
              📄 Supplier documents
            </NavLink>
          </>
        )}

        {/* Phase 10 — Commerce Integrations */}
        {isOwnerOrManager && (
          <>
            <p style={sectionLabel()}>Integrations</p>
            <NavLink to="/integrations" end style={({ isActive }) => getLinkStyle(isActive)}>
              🔌 Providers
            </NavLink>
            <NavLink to="/integrations/orders" style={({ isActive }) => getLinkStyle(isActive)}>
              📦 Imported Orders
            </NavLink>
            <NavLink to="/integrations/sync-logs" style={({ isActive }) => getLinkStyle(isActive)}>
              📊 Sync &amp; Errors
            </NavLink>
            <NavLink to="/integrations/notifications" style={({ isActive }) => getLinkStyle(isActive)}>
              💬 Notifications
            </NavLink>
          </>
        )}

        <p style={sectionLabel()}>Returns</p>
        <NavLink to="/returns" end style={({ isActive }) => getLinkStyle(isActive)}>
          🔄 Dashboard
        </NavLink>
        <NavLink to="/returns/process" style={({ isActive }) => getLinkStyle(isActive)}>
          ↩️ Process Return
        </NavLink>
        <NavLink to="/returns/exchange" style={({ isActive }) => getLinkStyle(isActive)}>
          🔁 Exchange
        </NavLink>
        <NavLink to="/returns/history" style={({ isActive }) => getLinkStyle(isActive)}>
          📜 History
        </NavLink>

        {isOwner && (
          <>
            <p style={sectionLabel()}>Reports</p>
            <NavLink to="/reports/sales" style={({ isActive }) => getLinkStyle(isActive)}>
              📈 Sales Report
            </NavLink>
            <NavLink to="/reports/inventory" style={({ isActive }) => getLinkStyle(isActive)}>
              🗃️ Inventory Reports
            </NavLink>
            <NavLink to="/reports/stock-movement" style={({ isActive }) => getLinkStyle(isActive)}>
              📦 Stock Movement
            </NavLink>
            <NavLink to="/reports/products" style={({ isActive }) => getLinkStyle(isActive)}>
              🏆 Product Analytics
            </NavLink>
            <NavLink to="/reports/customers" style={({ isActive }) => getLinkStyle(isActive)}>
              👤 Customer Analytics
            </NavLink>
            {/* C4 follow-up — existed on the backend with no nav entry at all */}
            <NavLink to="/reports/margin" style={({ isActive }) => getLinkStyle(isActive)}>
              📐 Margin Report
            </NavLink>
            <NavLink to="/reports/tax-hsn" style={({ isActive }) => getLinkStyle(isActive)}>
              🧾 Tax / HSN
            </NavLink>
            <NavLink to="/reports/customer-balances" style={({ isActive }) => getLinkStyle(isActive)}>
              💳 Customer Balances
            </NavLink>
            <NavLink to="/reports/supplier-payables" style={({ isActive }) => getLinkStyle(isActive)}>
              🏭 Supplier Payables
            </NavLink>
            {/* C4 final run (B.12): weighted-average valuation report (ADR-006 D3.4) */}
            <NavLink to="/reports/inventory-valuation" style={({ isActive }) => getLinkStyle(isActive)}>
              💰 Inventory Valuation
            </NavLink>
          </>
        )}

        {/* W5.1-0a (GAP-W5-001): the C4 daily reconciliation adds up every shop; the server allows only users
            who see every shop (a shop user uses the DayBook). */}
        {isOwnerOrManager && <p style={sectionLabel()}>Reconciliation</p>}
        {isOwner && (
          <NavLink to="/reconciliation/daily" style={({ isActive }) => getLinkStyle(isActive)}>
            🧮 Daily Reconciliation
          </NavLink>
        )}
        {/* W4 slice 4: the shop DayBook (owner/manager, matching the API policy). */}
        {isOwnerOrManager && (
          <NavLink to="/daybook" style={({ isActive }) => getLinkStyle(isActive)}>
            📒 DayBook
          </NavLink>
        )}
        {/* W4 slice 7: inventory and payment exception list (owner/manager, as the API) */}
        {isOwnerOrManager && (
          <NavLink to="/exceptions" style={({ isActive }) => getLinkStyle(isActive)}>
            🚩 Exceptions
          </NavLink>
        )}
        {/* W5 slice 1: painters and commission (owner/manager, as the API) */}
        {isOwnerOrManager && (
          <NavLink to="/painters" style={({ isActive }) => getLinkStyle(isActive)}>
            🎨 Painters
          </NavLink>
        )}
        {/* W5 slice 2: business reports by shop / entity / group (owner/manager, as the API) */}
        {isOwnerOrManager && (
          <NavLink to="/business-reports" style={({ isActive }) => getLinkStyle(isActive)}>
            📊 Business Reports
          </NavLink>
        )}
        {/* W5 slice 4: import / export job receipts (owner/manager, as the API) */}
        {isOwnerOrManager && (
          <NavLink to="/bulk-jobs" style={({ isActive }) => getLinkStyle(isActive)}>
            📦 Import / export jobs
          </NavLink>
        )}

        {isOwnerOrManager && (
          <>
            <p style={sectionLabel()}>GST &amp; Tax</p>
            <NavLink to="/gst/settings" style={({ isActive }) => getLinkStyle(isActive)}>
              ⚙️ GST Settings
            </NavLink>
            <NavLink to="/gst/hsn" style={({ isActive }) => getLinkStyle(isActive)}>
              🔢 HSN Codes
            </NavLink>
          </>
        )}

        {isOwnerOrManager && (
          <>
            
                        <p style={sectionLabel()}>Administration</p>
            {/* W5.1-3: unified admin centre */}
            <NavLink to="/admin/centre" style={({ isActive }) => getLinkStyle(isActive)}>
              🧭 Admin centre
            </NavLink>
            {/* W5.1-2a: scanner and printer profiles */}
            <NavLink to="/admin/devices" style={({ isActive }) => getLinkStyle(isActive)}>
              🖨️ Scanners &amp; printers
            </NavLink>
            <NavLink to="/admin/organization" style={({ isActive }) => getLinkStyle(isActive)}>
                            🏬 Shops &amp; Counters
            </NavLink>
            {isOwner && (
              <NavLink to="/admin/staff-access" style={({ isActive }) => getLinkStyle(isActive)}>
                🔑 Staff Access
              </NavLink>
            )}
            {isOwner && (
              <NavLink to="/admin/support-access" style={({ isActive }) => getLinkStyle(isActive)}>
                🤝 Support Access
              </NavLink>
            )}
            {/* W5 slice 6: backup evidence and diagnostics (owner, as the API) */}
            {isOwner && (
              <NavLink to="/admin/backup" style={({ isActive }) => getLinkStyle(isActive)}>
                💾 Backup &amp; Diagnostics
              </NavLink>
            )}
            {/* W6-1a: opening data import (owner, as the API) */}
            {isOwner && (
              <NavLink to="/admin/opening-import" style={({ isActive }) => getLinkStyle(isActive)}>
                📥 Opening Data Import
              </NavLink>
            )}
            {/* W5.1-0a (GAP-W5-001): audit rows have no shop; the server allows only users who see every shop */}
            {isOwner && (
              <NavLink to="/audit-log" style={({ isActive }) => getLinkStyle(isActive)}>
                📋 Audit Log
              </NavLink>
            )}
          </>
        )}
      
        <p style={sectionLabel()}>Settings</p>
        <NavLink to="/settings" style={({ isActive }) => getLinkStyle(isActive)}>
          🛠️ Settings
        </NavLink>
        {/* W5 slice 3: test the printer with a sample marked "not a bill" (any signed-in user) */}
        <NavLink to="/print/test" style={({ isActive }) => getLinkStyle(isActive)}>
          🖨️ Test print
        </NavLink>
      </nav>

      {/* Footer */}
      <div style={{ padding: '12px 16px', borderTop: '1px solid var(--rs-neutral-300)' }}>
        <p style={{ fontSize: '11px', color: 'var(--rs-neutral-600)', margin: 0, textAlign: 'center' }}>
                    Retail Management Solution
        </p>
      </div>
    </div>
  );
}
