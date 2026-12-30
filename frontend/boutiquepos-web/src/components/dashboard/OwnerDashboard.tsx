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

// P4 (productization): the cards, scope choice and table in the design package's look, rebuilt here. The whole
// card stays one link to its report (same drill-down as before).
function Card({ title, value, sub, to, testId }: { title: string; value: string; sub?: string; to: string; testId: string }) {
  return (
    <Link to={to} data-testid={testId} className="ui-panel ui-kpi rms-kpi-link">
      <span>{title}</span>
      <strong>{value}</strong>
      {sub && <small>{sub}</small>}
      <em>Open report →</em>
    </Link>
  );
}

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
    <section aria-label="Business figures" className="rms-owner-dash">
      <div className="rms-scope-row">
        <span>Show figures for:</span>
        <div role="group" aria-label="Dashboard scope" className="rms-scope-choice">
          <button type="button" className={`ui-choice${scope === 'Group' ? ' is-on' : ''}`} aria-pressed={scope === 'Group'} onClick={() => setScope('Group')}>All my shops</button>
          <button type="button" className={`ui-choice${scope === 'Shop' ? ' is-on' : ''}`} aria-pressed={scope === 'Shop'} disabled={!currentShop} onClick={() => setScope('Shop')}>
            {currentShop ? `This shop (${currentShop.code})` : 'This shop'}
          </button>
        </div>
      </div>

      {info && (
        <p data-testid="dashboard-scope" className="ui-sub rms-scope-info">
          {info.label} · shops: {info.shops.length === 0 ? 'single store' : info.shops.map((s) => s.code).join(', ')}
          {info.onlyYourShops ? ' (only the shops you are granted)' : ''} · posted records only · {info.dateBasis}
        </p>
      )}

      {error && (
        <div role="alert" className="ui-note is-danger">
          <span>{error}</span>{' '}
          <button type="button" className="ui-button" onClick={() => void load()}>Try again</button>
        </div>
      )}
      {loading && !error && <p className="ui-sub">Loading figures…</p>}

      {!loading && !error && today && month && (
        <>
          <h2 className="ui-sect">Today</h2>
          <div className="ui-kpis">
            <Card testId="kpi-today-sales" title="Sales before GST" value={money(today.total.salesTaxable)} sub={`${today.total.bills} bill(s)`} to={reportLink(dayParams, 'summary', 'day')} />
            <Card testId="kpi-today-returns" title="Returns before GST" value={money(today.total.returnsTaxable)} sub={`${today.total.returns} return(s)`} to={reportLink(dayParams, 'summary', 'day')} />
            <Card testId="kpi-today-net" title="Net sales before GST" value={money(today.total.netTaxable)} sub={`with GST: ${money(today.total.salesTotal)}`} to={reportLink(dayParams, 'summary', 'day')} />
          </div>
          {today.total.bills === 0 && today.total.returns === 0 && (
            <p data-testid="dashboard-empty-today" className="ui-sub rms-dash-empty">No posted bills or returns yet today.</p>
          )}

          <h2 className="ui-sect">This month</h2>
          <div className="ui-kpis">
            <Card testId="kpi-month-sales" title="Sales before GST" value={money(month.total.salesTaxable)} sub={`${month.total.bills} bill(s) · GST ${money(month.total.salesGst)}`} to={reportLink(monthParams, 'summary', 'month')} />
            <Card testId="kpi-month-returns" title="Returns before GST" value={money(month.total.returnsTaxable)} sub={`${month.total.returns} return(s)`} to={reportLink(monthParams, 'summary', 'month')} />
            <Card testId="kpi-month-net" title="Net sales before GST" value={money(month.total.netTaxable)} to={reportLink(monthParams, 'summary', 'month')} />
            <Card testId="kpi-month-purchases" title="Purchases (posted bills)" value={money(month.total.purchaseTotal)} sub={`${month.total.purchaseBills} bill(s)`} to={reportLink(monthParams, 'purchases')} />
          </div>

          <h2 className="ui-sect">Top products this month (by net value)</h2>
          {top && top.rows.length > 0 ? (
            <div className="ui-panel is-flush ui-table-wrap rms-top-products">
              <table className="ui-table">
                <thead><tr><th>Product</th><th className="num">Net qty</th><th className="num">Net value</th></tr></thead>
                <tbody>
                  {top.rows.map((r) => (
                    <tr key={r.key ?? r.name}>
                      <td>{r.name}{r.code ? ` (${r.code})` : ''}</td>
                      <td className="num">{qty(r.netQuantity)}</td>
                      <td className="num">{money(r.netTaxable)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ) : (
            <p data-testid="dashboard-empty-top" className="ui-sub">No products sold this month yet.</p>
          )}
          <p className="rms-dash-more"><Link to={reportLink(monthParams, 'movers')}>All fast movers →</Link></p>
        </>
      )}
    </section>
  );
}
