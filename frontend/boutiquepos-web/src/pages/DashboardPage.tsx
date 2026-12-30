// src/pages/DashboardPage.tsx
// Phase 6 — Extended dashboard. Consumes /dashboard/summary (full KPI set).
// KpiCard is extracted to src/components/reports/KpiCard.tsx.
// Phase 10 UI/UX — updated colors to design tokens, and added an actionable
// alert strip below the KPI row. This uses TWO existing, already-working
// functions (monitoringService.getErrorLogs and purchaseOrderService.getAll)
// — no new backend endpoint, no schema change. If either call fails for any
// reason, the strip is simply skipped — it never blocks the rest of the
// dashboard from loading.

import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { useAuth } from '../auth/useAuth';
import Icon from '../components/ui/Icon';
import { supplierDocumentService } from '../services/purchasing/supplierDocumentService';
import { dashboardService } from '../services/reports/reportsService';
import { monitoringService } from '../services/integrations/monitoringService';
import { purchaseOrderService } from '../services/purchaseOrders/purchaseOrderService';
import KpiCard from '../components/reports/KpiCard';
import OwnerDashboard from '../components/dashboard/OwnerDashboard';
import BackupWarning from '../components/dashboard/BackupWarning';
import type { DashboardSummary } from '../types/reports';

const fmt = (n: number) =>
  '₹' + n.toLocaleString('en-IN', { minimumFractionDigits: 0, maximumFractionDigits: 0 });

export default function DashboardPage() {
  const { user } = useAuth();
  const [data, setData] = useState<DashboardSummary | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');

  // Alert strip state — separate from the main dashboard load, and never
  // blocking or erroring the page if these two calls fail.
  const [syncErrorCount, setSyncErrorCount] = useState(0);
  const [pendingPoCount, setPendingPoCount] = useState(0);
  // P4: supplier bills taken in and waiting for a person to check them (read from the existing list counts).
  const [billsToCheck, setBillsToCheck] = useState(0);

  // W2 slice 10 (GAP-W1-007, manual check 21 Dec 2026): integration errors and purchase orders
  // are owner / manager data on the server; a cashier's dashboard no longer asks for them (it got
  // a 403 and the "no permission" notice).
  const managerData = user?.role === 'BoutiqueOwner' || user?.role === 'StoreManager' || user?.role === 'SuperAdmin';

  useEffect(() => {
    dashboardService
      .getSummary()
      .then(setData)
      .catch(() => setError('Failed to load dashboard. Please refresh.'))
      .finally(() => setLoading(false));

    if (!managerData) return;

    monitoringService
      .getErrorLogs()
      .then((logs) => setSyncErrorCount(logs.filter((l) => l.resolvedAt == null).length))
      .catch(() => {
        /* silently skip — alert strip just won't show this item */
      });

    purchaseOrderService
      .getAll({ status: 'Submitted' })
      .then((pos) => setPendingPoCount(pos.length))
      .catch(() => {
        /* silently skip — alert strip just won't show this item */
      });

    supplierDocumentService
      .list()
      .then((l) => setBillsToCheck((l.statusCounts?.Received ?? 0) + (l.statusCounts?.ReviewRequired ?? 0)))
      .catch(() => { /* skipped: the line just won't show */ });
  }, [managerData]);

  const lowStockCount = data?.lowStockAlertCount ?? 0;
  const hasAlerts = lowStockCount > 0 || syncErrorCount > 0 || pendingPoCount > 0 || billsToCheck > 0;
  const today = new Date().toLocaleDateString('en-IN', { weekday: 'long', day: '2-digit', month: 'short', year: 'numeric' });
  // What the "Needs attention" box looks at, so an empty box is not read as "all is well" in general.
  const watched = managerData
    ? 'low stock, purchase orders to approve, supplier bills to check and sync errors'
    : 'low stock';

  // P4 (productization): the design package's dashboard layout (head with My shift / Open counter, figures on the
  // left, "Needs attention" on the right), rebuilt here. Owners and managers keep the scoped, posted-only figures of
  // W5 slice 5; a cashier keeps the counter figures. No figure is new or worked out differently.
  return (
    <div className="ui-page rms-dash">
      <div className="ui-head">
        <div>
          <h1 className="ui-title">Welcome, {user?.fullName}</h1>
          <p className="ui-sub">
            {today}.{' '}
            {managerData
              ? 'Business overview from posted bills, returns and purchases. Choose the shop or all your shops; open any figure for its report.'
              : data?.limitedToYourShops
                ? 'Business overview — figures cover only the shops you are granted.'
                : 'Business overview — figures cover all your shops together.'}
          </p>
        </div>
        <div className="ui-actions">
          <Link className="ui-button" to="/shifts/mine">My shift</Link>
          <Link className="ui-button is-primary" to="/counter">Open counter</Link>
        </div>
      </div>

      {/* W6-2: backup needs attention (owner only, as the backup records on the server). */}
      {(user?.role === 'BoutiqueOwner' || user?.role === 'SuperAdmin') && <BackupWarning />}

      <div className="ui-split">
        <div>
          {/* W5 slice 5 (W5-05): owner / manager figures by scope, tied to posted records, with drill-down. */}
          {managerData && <OwnerDashboard />}

          {error && <div role="alert" className="ui-note is-danger">{error}</div>}

          {loading ? (
            <p className="ui-sub">Loading…</p>
          ) : (
            <>
              {/* W5 slice 5: the whole-business C4 sales cards stay for the counter view only. */}
              {!managerData && (<>
                <h2 className="ui-sect">Today and this week</h2>
                <div className="ui-kpis">
                  <KpiCard title="Today's sales" value={fmt(data?.todaySales ?? 0)} subValue={`${data?.todayInvoiceCount ?? 0} invoices`} />
                  <KpiCard title="Week sales" value={fmt(data?.weekSales ?? 0)} subValue={`${data?.weekInvoiceCount ?? 0} invoices`} />
                </div>
                <h2 className="ui-sect">This month</h2>
                <div className="ui-kpis">
                  <KpiCard title="Gross sales" value={fmt(data?.monthSales ?? 0)} subValue={`${data?.monthInvoiceCount ?? 0} invoices`} />
                  <KpiCard title="Returns" value={fmt(data?.monthReturnValue ?? 0)} subValue={`${data?.monthReturnCount ?? 0} returns`} />
                  <KpiCard title="Net sales" value={fmt(data?.monthNetSales ?? 0)} />
                </div>
              </>)}

              <h2 className="ui-sect">{managerData ? 'Stock and catalogue' : 'Catalogue'}</h2>
              <div className="ui-kpis">
                <KpiCard title="Low stock alerts" value={lowStockCount} to="/inventory/low-stock" />
                <KpiCard title="Active products" value={data?.totalActiveProducts ?? 0} />
                <KpiCard title="Active customers" value={data?.totalActiveCustomers ?? 0} />
              </div>
            </>
          )}
        </div>

        <section className="ui-panel is-flush rms-attention" aria-label="Needs attention" data-testid="needs-attention">
          <div className="ui-panel-head"><h2>Needs attention</h2></div>
          {lowStockCount > 0 && (
            <AlertRow tone="warning" text={`${lowStockCount} product${lowStockCount > 1 ? 's' : ''} running low on stock.`} href="/inventory/low-stock" />
          )}
          {pendingPoCount > 0 && (
            <AlertRow tone="info" text={`${pendingPoCount} purchase order${pendingPoCount > 1 ? 's' : ''} awaiting approval.`} href="/purchase-orders" />
          )}
          {billsToCheck > 0 && (
            <AlertRow tone="info" text={`${billsToCheck} supplier bill${billsToCheck > 1 ? 's' : ''} to check.`} href="/supplier-documents" />
          )}
          {syncErrorCount > 0 && (
            <AlertRow tone="danger" text={`${syncErrorCount} unresolved sync error${syncErrorCount > 1 ? 's' : ''} in Integrations.`} href="/integrations/sync-logs" />
          )}
          {!hasAlerts && <p className="rms-attention-empty">Nothing waiting.</p>}
          <p className="rms-attention-scope">Checks: {watched}.</p>
        </section>
      </div>
    </div>
  );
}

/** One line of work that waits, with the page where it is done (P4: the design package's to-do line, rebuilt here). */
function AlertRow({ tone, text, href }: { tone: 'warning' | 'danger' | 'info'; text: string; href: string }) {
  return (
    <Link to={href} className={`ui-todo is-${tone}`}>
      <Icon name={tone === 'info' ? 'info' : 'warning'} /> <span>{text}</span> <Icon name="chevron" size={15} />
    </Link>
  );
}
