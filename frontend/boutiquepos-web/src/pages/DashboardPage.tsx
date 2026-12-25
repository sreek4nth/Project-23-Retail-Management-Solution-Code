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
import { useAuth } from '../auth/useAuth';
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
  }, [managerData]);

  const gridStyle: React.CSSProperties = {
    display: 'grid',
    gridTemplateColumns: 'repeat(auto-fill, minmax(160px, 1fr))',
    gap: 'var(--rs-space-4)',
    marginBottom: 'var(--rs-space-8)',
  };

  const sectionTitle: React.CSSProperties = {
    fontSize: '15px',
    fontWeight: 600,
    color: 'var(--rs-neutral-600)',
    margin: '0 0 16px 0',
  };

  const lowStockCount = data?.lowStockAlertCount ?? 0;
  const hasAlerts = lowStockCount > 0 || syncErrorCount > 0 || pendingPoCount > 0;

  return (
    <div style={{ padding: 'clamp(12px, 4vw, 32px)', maxWidth: '1200px' }}>
      {/* Header */}
      <div style={{ marginBottom: '28px' }}>
        <h2 style={{ fontSize: '22px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: '0 0 4px 0' }}>
          Welcome, {user?.fullName}
        </h2>
        <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: 0 }}>
          {managerData
            ? 'Business overview from posted bills, returns and purchases. Choose the shop or all your shops; open any figure for its report.'
            : data?.limitedToYourShops
              ? 'Business overview — figures cover only the shops you are granted.'
              : 'Business overview — figures cover all your shops together.'}
        </p>
      </div>

      {/* W6-2: backup needs attention (owner only, as the backup records on the server). */}
      {(user?.role === 'BoutiqueOwner' || user?.role === 'SuperAdmin') && <BackupWarning />}

      {/* W5 slice 5 (W5-05): owner / manager figures by scope, tied to posted records, with drill-down. */}
      {managerData && <OwnerDashboard />}

      {error && (
        <div
          style={{
            background: 'var(--rs-danger-bg)',
            border: '1px solid var(--rs-danger)',
            borderRadius: 'var(--rs-radius)',
            padding: '12px 16px',
            color: 'var(--rs-danger)',
            marginBottom: '24px',
          }}
        >
          {error}
        </div>
      )}

      {loading ? (
        <div style={{ color: 'var(--rs-neutral-600)', fontSize: '14px' }}>Loading…</div>
      ) : (
        <>
          {/* ── Today ───────────────────────────────────────────────── */}
          <p style={sectionTitle}>{managerData ? 'Stock' : 'Today'}</p>
          <div style={gridStyle}>
            {!managerData && (
              <KpiCard
                title="Today's Sales"
                value={fmt(data?.todaySales ?? 0)}
                subValue={`${data?.todayInvoiceCount ?? 0} invoices`}
                accent="var(--rs-primary)"
              />
            )}
            <KpiCard
              title="Low Stock Alerts"
              value={lowStockCount}
              accent={lowStockCount > 0 ? 'var(--rs-warning)' : 'var(--rs-success)'}
            />
          </div>

          {/* ── Alert strip ─────────────────────────────────────────── */}
          {hasAlerts && (
            <div style={{ marginBottom: 'var(--rs-space-8)', display: 'flex', flexDirection: 'column', gap: 'var(--rs-space-2)' }}>
              {lowStockCount > 0 && (
                <AlertRow
                  tone="warning"
                  text={`${lowStockCount} product${lowStockCount > 1 ? 's' : ''} running low on stock.`}
                  href="/inventory/low-stock"
                />
              )}
              {syncErrorCount > 0 && (
                <AlertRow
                  tone="danger"
                  text={`${syncErrorCount} unresolved sync error${syncErrorCount > 1 ? 's' : ''} in Integrations.`}
                  href="/integrations/sync-logs"
                />
              )}
              {pendingPoCount > 0 && (
                <AlertRow
                  tone="info"
                  text={`${pendingPoCount} purchase order${pendingPoCount > 1 ? 's' : ''} awaiting approval.`}
                  href="/purchase-orders"
                />
              )}
            </div>
          )}

          {/* W5 slice 5: the whole-business C4 sales cards stay for the counter view only; owners and managers
              use the scoped figures above. */}
          {!managerData && (<>
          {/* ── This Week ───────────────────────────────────────────── */}
          <p style={sectionTitle}>This Week</p>
          <div style={gridStyle}>
            <KpiCard
              title="Week Sales"
              value={fmt(data?.weekSales ?? 0)}
              subValue={`${data?.weekInvoiceCount ?? 0} invoices`}
              accent="var(--rs-primary)"
            />
          </div>

          {/* ── This Month ──────────────────────────────────────────── */}
          <p style={sectionTitle}>This Month</p>
          <div style={gridStyle}>
            <KpiCard
              title="Gross Sales"
              value={fmt(data?.monthSales ?? 0)}
              subValue={`${data?.monthInvoiceCount ?? 0} invoices`}
              accent="var(--rs-info)"
            />
            <KpiCard
              title="Returns"
              value={fmt(data?.monthReturnValue ?? 0)}
              subValue={`${data?.monthReturnCount ?? 0} returns`}
              accent="var(--rs-danger)"
            />
            <KpiCard title="Net Sales" value={fmt(data?.monthNetSales ?? 0)} accent="var(--rs-success)" />
          </div>
          </>)}

          {/* ── Catalogue ───────────────────────────────────────────── */}
          <p style={sectionTitle}>Catalogue</p>
          <div style={gridStyle}>
            <KpiCard title="Active Products" value={data?.totalActiveProducts ?? 0} accent="var(--rs-accent)" />
            <KpiCard title="Active Customers" value={data?.totalActiveCustomers ?? 0} accent="var(--rs-info)" />
          </div>
        </>
      )}
    </div>
  );
}

/** Small clickable alert row — success/warning/danger/info tones from the design system. */
function AlertRow({ tone, text, href }: { tone: 'success' | 'warning' | 'danger' | 'info'; text: string; href: string }) {
  const colors = {
    success: { border: 'var(--rs-success)', bg: 'var(--rs-success-bg)' },
    warning: { border: 'var(--rs-warning)', bg: 'var(--rs-warning-bg)' },
    danger: { border: 'var(--rs-danger)', bg: 'var(--rs-danger-bg)' },
    info: { border: 'var(--rs-info)', bg: 'var(--rs-info-bg)' },
  }[tone];

  return (
    <a
      href={href}
      style={{
        display: 'block',
        padding: '10px 16px',
        background: colors.bg,
        borderLeft: `3px solid ${colors.border}`,
        borderRadius: 'var(--rs-radius)',
        fontSize: '13px',
        color: 'var(--rs-neutral-900)',
        textDecoration: 'none',
      }}
    >
      {text} →
    </a>
  );
}