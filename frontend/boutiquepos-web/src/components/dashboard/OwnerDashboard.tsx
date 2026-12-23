// W5 slice 5 (W5-05; UX-06): owner / manager dashboard. Every figure comes from the W5-2 business reports, so it is
// read from posted records only, for the chosen scope (the shop you are working in, or all your shops), with the
// date basis shown. Each figure opens the matching report (drill-down). Loading, empty and failure states are shown;
// the cards wrap on a narrow screen.
import { useCallback, useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { getApiError } from '../../api/apiError';
import { businessReportsService, money, qty } from '../../services/businessReports/businessReportsService';
import { useShop } from '../../shop/ShopContext';
import type { BusinessSummary, ItemReport, ReportScopeKind, ReportScopeParams } from '../../types/businessReports';

const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;

/** Link to the business reports page with the same scope and dates (it loads them on opening). */
export function reportLink(p: ReportScopeParams, tab: string, period?: 'day' | 'month'): string {
  const q = new URLSearchParams({ tab, scope: p.scope, from: p.from, to: p.to });
  if (p.scope === 'Shop' && p.shopId) q.set('shopId', p.shopId);
  if (period) q.set('period', period);
  return `/business-reports?${q.toString()}`;
}

function Card({ title, value, sub, to, testId }: { title: string; value: string; sub?: string; to: string; testId: string }) {
  return (
    <Link to={to} data-testid={testId} style={{
      display: 'block', textDecoration: 'none', color: 'var(--rs-neutral-900)', background: 'var(--rs-white, #fff)',
      border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '12px 14px', minWidth: 0,
    }}>
      <div style={{ fontSize: 12, color: 'var(--rs-neutral-600)' }}>{title}</div>
      <div style={{ fontSize: 20, fontWeight: 700, margin: '4px 0', overflowWrap: 'anywhere' }}>{value}</div>
      {sub && <div style={{ fontSize: 12, color: 'var(--rs-neutral-600)' }}>{sub}</div>}
      <div style={{ fontSize: 11, color: 'var(--rs-primary)', marginTop: 4 }}>Open report →</div>
    </Link>
  );
}

const grid: React.CSSProperties = { display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(150px, 1fr))', gap: 12, marginBottom: 20 };
const section: React.CSSProperties = { fontSize: 15, fontWeight: 600, color: 'var(--rs-neutral-600)', margin: '0 0 10px 0' };

export default function OwnerDashboard() {
  const { currentShop } = useShop();
  const [scope, setScope] = useState<ReportScopeKind>('Group');
  const [today, setToday] = useState<BusinessSummary | null>(null);
  const [month, setMonth] = useState<BusinessSummary | null>(null);
  const [top, setTop] = useState<ItemReport | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');

  const now = new Date();
  const todayIso = iso(now);
  const monthStart = iso(new Date(now.getFullYear(), now.getMonth(), 1));
  const shopId = scope === 'Shop' ? currentShop?.shopId : undefined;
  const dayParams: ReportScopeParams = { scope, shopId, from: todayIso, to: todayIso };
  const monthParams: ReportScopeParams = { scope, shopId, from: monthStart, to: todayIso };

  const load = useCallback(async () => {
    if (scope === 'Shop' && !shopId) return;
    setLoading(true);
    setError('');
    try {
      const d: ReportScopeParams = { scope, shopId, from: todayIso, to: todayIso };
      const m: ReportScopeParams = { scope, shopId, from: monthStart, to: todayIso };
      const [t, mo, it] = await Promise.all([
        businessReportsService.summary(d, 'day'),
        businessReportsService.summary(m, 'month'),
        businessReportsService.items(m, 'product', 'value', 5),
      ]);
      setToday(t);
      setMonth(mo);
      setTop(it);
    } catch (err) {
      setError(getApiError(err, 'The dashboard figures could not be loaded.').message);
    } finally {
      setLoading(false);
    }
  }, [scope, shopId, todayIso, monthStart]);

  useEffect(() => { void load(); }, [load]);

  const info = month?.scopeInfo;
  return (
    <section aria-label="Business figures" style={{ marginBottom: 24 }}>
      <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8, alignItems: 'center', marginBottom: 10 }}>
        <span style={{ fontSize: 13 }}>Show figures for:</span>
        <div role="group" aria-label="Dashboard scope" style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
          <button type="button" aria-pressed={scope === 'Group'} onClick={() => setScope('Group')}
            style={{ fontWeight: scope === 'Group' ? 700 : 400 }}>All my shops</button>
          <button type="button" aria-pressed={scope === 'Shop'} disabled={!currentShop} onClick={() => setScope('Shop')}
            style={{ fontWeight: scope === 'Shop' ? 700 : 400 }}>
            {currentShop ? `This shop (${currentShop.code})` : 'This shop'}
          </button>
        </div>
      </div>

      {info && (
        <p data-testid="dashboard-scope" style={{ fontSize: 12, color: 'var(--rs-neutral-600)', margin: '0 0 12px 0' }}>
          {info.label} · shops: {info.shops.length === 0 ? 'single store' : info.shops.map((s) => s.code).join(', ')}
          {info.onlyYourShops ? ' (only the shops you are granted)' : ''} · posted records only · {info.dateBasis}
        </p>
      )}

      {error && (
        <div role="alert" style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)', padding: '10px 14px', color: 'var(--rs-danger)', marginBottom: 16, display: 'flex', gap: 10, alignItems: 'center', flexWrap: 'wrap' }}>
          <span>{error}</span>
          <button type="button" onClick={() => void load()}>Try again</button>
        </div>
      )}
      {loading && !error && <div style={{ color: 'var(--rs-neutral-600)', fontSize: 14, marginBottom: 16 }}>Loading figures…</div>}

      {!loading && !error && today && month && (
        <>
          <p style={section}>Today</p>
          <div style={grid}>
            <Card testId="kpi-today-sales" title="Sales before GST" value={money(today.total.salesTaxable)} sub={`${today.total.bills} bill(s)`} to={reportLink(dayParams, 'summary', 'day')} />
            <Card testId="kpi-today-returns" title="Returns before GST" value={money(today.total.returnsTaxable)} sub={`${today.total.returns} return(s)`} to={reportLink(dayParams, 'summary', 'day')} />
            <Card testId="kpi-today-net" title="Net sales before GST" value={money(today.total.netTaxable)} sub={`with GST: ${money(today.total.salesTotal)}`} to={reportLink(dayParams, 'summary', 'day')} />
          </div>
          {today.total.bills === 0 && today.total.returns === 0 && (
            <p data-testid="dashboard-empty-today" style={{ fontSize: 13, color: 'var(--rs-neutral-600)', margin: '-8px 0 16px 0' }}>No posted bills or returns yet today.</p>
          )}

          <p style={section}>This month</p>
          <div style={grid}>
            <Card testId="kpi-month-sales" title="Sales before GST" value={money(month.total.salesTaxable)} sub={`${month.total.bills} bill(s) · GST ${money(month.total.salesGst)}`} to={reportLink(monthParams, 'summary', 'month')} />
            <Card testId="kpi-month-returns" title="Returns before GST" value={money(month.total.returnsTaxable)} sub={`${month.total.returns} return(s)`} to={reportLink(monthParams, 'summary', 'month')} />
            <Card testId="kpi-month-net" title="Net sales before GST" value={money(month.total.netTaxable)} to={reportLink(monthParams, 'summary', 'month')} />
            <Card testId="kpi-month-purchases" title="Purchases (posted bills)" value={money(month.total.purchaseTotal)} sub={`${month.total.purchaseBills} bill(s)`} to={reportLink(monthParams, 'purchases')} />
          </div>

          <p style={section}>Top products this month (by net value)</p>
          {top && top.rows.length > 0 ? (
            <div style={{ overflowX: 'auto', marginBottom: 8 }}>
              <table style={{ borderCollapse: 'collapse', width: '100%', fontSize: 13 }}>
                <thead><tr>
                  <th style={{ textAlign: 'left', padding: '4px 6px' }}>Product</th>
                  <th style={{ textAlign: 'right', padding: '4px 6px' }}>Net qty</th>
                  <th style={{ textAlign: 'right', padding: '4px 6px' }}>Net value</th>
                </tr></thead>
                <tbody>
                  {top.rows.map((r) => (
                    <tr key={r.key ?? r.name}>
                      <td style={{ padding: '4px 6px', borderTop: '1px solid var(--rs-neutral-200)' }}>{r.name}{r.code ? ` (${r.code})` : ''}</td>
                      <td style={{ padding: '4px 6px', borderTop: '1px solid var(--rs-neutral-200)', textAlign: 'right' }}>{qty(r.netQuantity)}</td>
                      <td style={{ padding: '4px 6px', borderTop: '1px solid var(--rs-neutral-200)', textAlign: 'right' }}>{money(r.netTaxable)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ) : (
            <p data-testid="dashboard-empty-top" style={{ fontSize: 13, color: 'var(--rs-neutral-600)' }}>No products sold this month yet.</p>
          )}
          <Link to={reportLink(monthParams, 'movers')} style={{ fontSize: 12 }}>All fast movers →</Link>
        </>
      )}
    </section>
  );
}
