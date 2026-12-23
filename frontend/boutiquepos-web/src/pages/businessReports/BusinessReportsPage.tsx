// W5 slice 2 (W5-02; NR-20; ADM-14, OPS-17): business reports for one shop, one legal entity or the whole group.
// Read only. Every answer shows its scope, the shops it covers and its date basis. Click a count to see the
// posted documents behind it. A manager sees only the shops granted to them; cost and margin only with cost access.
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { useAuth } from '../../auth/useAuth';
import { getApiError } from '../../api/apiError';
import { DeniedNotice, LoadingNotice, ScrollBox } from '../../components/common/StateNotices';
import { organizationService } from '../../services/organization/organizationService';
import {
  businessReportsService, documentLink, money, NO_BRAND, qty,
} from '../../services/businessReports/businessReportsService';
import type { MyShop } from '../../types/organization';
import type {
  BusinessSummary, DocumentFilter, ItemDimension, ItemReport, ItemSort, PurchaseReport, ReportDocuments,
  ReportScopeInfo, ReportScopeKind, ReportScopeParams, StockDimension, StockReport,
} from '../../types/businessReports';

type Tab = 'summary' | 'brand' | 'category' | 'movers' | 'purchases' | 'stock';
const TABS: { id: Tab; label: string }[] = [
  { id: 'summary', label: 'Summary' },
  { id: 'brand', label: 'By brand' },
  { id: 'category', label: 'By category' },
  { id: 'movers', label: 'Fast movers' },
  { id: 'purchases', label: 'Purchases' },
  { id: 'stock', label: 'Stock now' },
];

const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
const firstOfMonth = () => { const d = new Date(); return iso(new Date(d.getFullYear(), d.getMonth(), 1)); };

const th: React.CSSProperties = { textAlign: 'left', padding: '6px 8px', borderBottom: '1px solid var(--rs-neutral-300)', fontSize: 12, whiteSpace: 'nowrap' };
const td: React.CSSProperties = { padding: '6px 8px', borderBottom: '1px solid var(--rs-neutral-200)', fontSize: 13 };
const num: React.CSSProperties = { ...td, textAlign: 'right', whiteSpace: 'nowrap' };
const linkButton: React.CSSProperties = { background: 'none', border: 'none', color: 'var(--rs-primary, #2563eb)', cursor: 'pointer', padding: 0, textDecoration: 'underline', font: 'inherit' };

function ScopeBox({ info }: { info: ReportScopeInfo }) {
  return (
    <div data-testid="scope-info" style={{ background: 'var(--rs-neutral-50, #f8fafc)', border: '1px solid var(--rs-neutral-200)', borderRadius: 6, padding: '10px 12px', margin: '12px 0', fontSize: 13 }}>
      <div><strong>{info.label}</strong> · {info.from === info.to ? info.from : `${info.from} to ${info.to}`}</div>
      <div>Shops: {info.shops.length === 0 ? '(single store)' : info.shops.map((s) => `${s.code}${s.isMain ? ' (main)' : ''}`).join(', ')}</div>
      <div>Date basis: {info.dateBasis}</div>
      {info.onlyYourShops && <div style={{ color: 'var(--rs-warning, #b45309)' }}>Only the shops you are granted are included.</div>}
      {info.notes.filter((n) => !n.startsWith('Only the shops')).map((n) => <div key={n} style={{ color: 'var(--rs-neutral-600)' }}>{n}</div>)}
    </div>
  );
}

export default function BusinessReportsPage() {
  const { user } = useAuth();
  const role = user?.role ?? '';
  const allowed = ['BoutiqueOwner', 'SuperAdmin', 'StoreManager'].includes(role);

  // W5 slice 5: a dashboard figure opens this page with its scope, dates and tab in the address; it loads at once.
  const [params0] = useSearchParams();
  const urlTab = params0.get('tab');
  const urlScope = params0.get('scope');
  const fromLink = urlTab !== null && TABS.some((t) => t.id === urlTab);
  const [shops, setShops] = useState<MyShop[]>([]);
  const [scope, setScope] = useState<ReportScopeKind>(urlScope === 'Shop' || urlScope === 'Entity' ? urlScope : 'Group');
  const [shopId, setShopId] = useState(params0.get('shopId') ?? '');
  const [entityId, setEntityId] = useState(params0.get('legalEntityId') ?? '');
  const [from, setFrom] = useState(params0.get('from') ?? firstOfMonth());
  const [to, setTo] = useState(params0.get('to') ?? iso(new Date()));
  const [period, setPeriod] = useState<'day' | 'month'>(params0.get('period') === 'month' ? 'month' : 'day');
  const [sortBy, setSortBy] = useState<ItemSort>('value');
  const [stockBy, setStockBy] = useState<StockDimension>('place');
  const [tab, setTab] = useState<Tab>(fromLink ? (urlTab as Tab) : 'summary');
  const autoLoaded = useRef(false);

  const [summary, setSummary] = useState<BusinessSummary | null>(null);
  const [items, setItems] = useState<ItemReport | null>(null);
  const [purchases, setPurchases] = useState<PurchaseReport | null>(null);
  const [stock, setStock] = useState<StockReport | null>(null);
  const [docs, setDocs] = useState<ReportDocuments | null>(null);
  const [docFilter, setDocFilter] = useState<DocumentFilter | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');
  const [denied, setDenied] = useState('');

  useEffect(() => {
    if (!allowed) return;
    organizationService.getMyScope()
      .then((r) => setShops(r.data.shops ?? []))
      .catch(() => setShops([]));
  }, [allowed]);

  const entities = useMemo(() => {
    const seen = new Map<string, string>();
    shops.forEach((s) => { if (!seen.has(s.legalEntityId)) seen.set(s.legalEntityId, s.legalEntityName); });
    return Array.from(seen, ([id, name]) => ({ id, name }));
  }, [shops]);

  const params: ReportScopeParams = useMemo(() => ({
    scope, from, to,
    shopId: scope === 'Shop' ? shopId || undefined : undefined,
    legalEntityId: scope === 'Entity' ? entityId || undefined : undefined,
  }), [scope, from, to, shopId, entityId]);

  const scopeReady = scope === 'Group' || (scope === 'Shop' && !!shopId) || (scope === 'Entity' && !!entityId);

  const fail = (err: unknown) => {
    const e = getApiError(err, 'The report could not be loaded.');
    if (e.status === 403) setDenied(e.message); else setError(e.message);
  };

  const load = useCallback(async () => {
    if (!scopeReady) return;
    setLoading(true);
    setError('');
    setDenied('');
    setDocs(null);
    setDocFilter(null);
    try {
      if (tab === 'summary') setSummary(await businessReportsService.summary(params, period));
      else if (tab === 'brand') setItems(await businessReportsService.items(params, 'brand', sortBy, 50));
      else if (tab === 'category') setItems(await businessReportsService.items(params, 'category', sortBy, 50));
      else if (tab === 'movers') setItems(await businessReportsService.items(params, 'product', sortBy === 'margin' ? 'quantity' : sortBy, 20));
      else if (tab === 'purchases') setPurchases(await businessReportsService.purchases(params, 50));
      else setStock(await businessReportsService.stock(params, stockBy));
    } catch (err) {
      fail(err);
    } finally {
      setLoading(false);
    }
  }, [tab, params, period, sortBy, stockBy, scopeReady]);

  useEffect(() => {
    if (!allowed || !fromLink || autoLoaded.current || !scopeReady) return;
    autoLoaded.current = true;
    void load();
  }, [allowed, fromLink, scopeReady, load]);

  // A shown report belongs to the choices it was made with. When the scope, shop, entity,
  // dates or grouping change, the old figures are cleared so they are never read as the new scope.
  useEffect(() => {
    setSummary(null);
    setItems(null);
    setPurchases(null);
    setStock(null);
    setDocs(null);
    setDocFilter(null);
  }, [params, period, sortBy, stockBy]);

  const openDocs = async (f: DocumentFilter, page = 1) => {
    setDocFilter(f);
    setError('');
    try {
      setDocs(await businessReportsService.documents(params, f, page));
    } catch (err) {
      fail(err);
    }
  };

  if (!allowed) return <DeniedNotice message="Reports are for an owner or a manager." />;

  const shopCode = (id: string | null) => shops.find((s) => s.shopId === id)?.code ?? (id ? '' : 'main');
  const itemDimension: ItemDimension | null = tab === 'brand' ? 'brand' : tab === 'category' ? 'category' : tab === 'movers' ? 'product' : null;
  const itemFilter = (key: string | null): DocumentFilter => itemDimension === 'brand'
    ? { kind: 'sales', title: 'Bills with this brand', brandId: key ?? NO_BRAND }
    : itemDimension === 'category'
      ? { kind: 'sales', title: 'Bills with this category', categoryId: key ?? undefined }
      : { kind: 'sales', title: 'Bills with this product', productId: key ?? undefined };

  return (
    <div style={{ padding: 24, maxWidth: 1300 }}>
      <h2 style={{ fontSize: 22, fontWeight: 700, margin: '0 0 4px 0' }}>Business Reports</h2>
      <p style={{ fontSize: 13, color: 'var(--rs-neutral-600)', margin: '0 0 12px 0' }}>
        Posted records only. Choose one shop, one legal entity or the whole group.
      </p>

      <div style={{ display: 'flex', flexWrap: 'wrap', gap: 10, alignItems: 'end' }}>
        <label>Scope<br />
          <select aria-label="Scope" value={scope} onChange={(e) => setScope(e.target.value as ReportScopeKind)}>
            <option value="Group">Whole group</option>
            <option value="Entity">Legal entity</option>
            <option value="Shop">Shop</option>
          </select>
        </label>
        {scope === 'Entity' && (
          <label>Entity<br />
            <select aria-label="Entity" value={entityId} onChange={(e) => setEntityId(e.target.value)}>
              <option value="">Choose…</option>
              {entities.map((e) => <option key={e.id} value={e.id}>{e.name}</option>)}
            </select>
          </label>
        )}
        {scope === 'Shop' && (
          <label>Shop<br />
            <select aria-label="Shop" value={shopId} onChange={(e) => setShopId(e.target.value)}>
              <option value="">Choose…</option>
              {shops.map((s) => <option key={s.shopId} value={s.shopId}>{s.code} · {s.name}</option>)}
            </select>
          </label>
        )}
        {tab !== 'stock' && (
          <>
            <label>From<br /><input aria-label="From" type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></label>
            <label>To<br /><input aria-label="To" type="date" value={to} onChange={(e) => setTo(e.target.value)} /></label>
          </>
        )}
        {tab === 'summary' && (
          <label>Per<br />
            <select aria-label="Per" value={period} onChange={(e) => setPeriod(e.target.value as 'day' | 'month')}>
              <option value="day">Day (up to 62 days)</option>
              <option value="month">Month (up to 1 year)</option>
            </select>
          </label>
        )}
        {(tab === 'brand' || tab === 'category' || tab === 'movers') && (
          <label>Rank by<br />
            <select aria-label="Rank by" value={sortBy} onChange={(e) => setSortBy(e.target.value as ItemSort)}>
              <option value="value">Net value (before GST)</option>
              <option value="quantity">Net quantity</option>
              {tab !== 'movers' && items?.scopeInfo.costShown !== false && <option value="margin">Margin</option>}
            </select>
          </label>
        )}
        {tab === 'stock' && (
          <label>Group by<br />
            <select aria-label="Group by" value={stockBy} onChange={(e) => setStockBy(e.target.value as StockDimension)}>
              <option value="place">Place</option>
              <option value="brand">Brand</option>
              <option value="category">Category</option>
            </select>
          </label>
        )}
        <button type="button" onClick={() => void load()} disabled={loading || !scopeReady}>{loading ? 'Loading…' : 'Show'}</button>
      </div>

      <div role="tablist" style={{ display: 'flex', gap: 6, margin: '14px 0 0 0', borderBottom: '1px solid var(--rs-neutral-300)' }}>
        {TABS.map((t) => (
          <button key={t.id} role="tab" aria-selected={tab === t.id} type="button"
            onClick={() => { setTab(t.id); setDocs(null); setDocFilter(null); }}
            style={{ border: 'none', borderBottom: tab === t.id ? '3px solid var(--rs-primary, #0f5f6b)' : '3px solid transparent', borderRadius: 0, background: tab === t.id ? 'var(--rs-neutral-200, #e5e7eb)' : 'transparent', color: 'var(--rs-neutral-900, #111827)', padding: '6px 12px', cursor: 'pointer', fontWeight: tab === t.id ? 700 : 400 }}>
            {t.label}
          </button>
        ))}
      </div>

      {denied && <DeniedNotice message={denied} />}
      {error && <div role="alert" style={{ color: 'var(--rs-danger)', margin: '10px 0' }}>{error}</div>}
      {loading && <LoadingNotice what="the report" />}

      {!loading && tab === 'summary' && summary && (
        <>
          <ScopeBox info={summary.scopeInfo} />
          <ScrollBox>
            <table style={{ borderCollapse: 'collapse', width: '100%' }}>
              <thead><tr>
                <th style={th}>{summary.period === 'month' ? 'Month' : 'Day'}</th>
                <th style={th}>Bills</th><th style={th}>Sales before GST</th><th style={th}>GST</th><th style={th}>Sales total</th>
                <th style={th}>Returns</th><th style={th}>Returns before GST</th><th style={th}>Net sales before GST</th>
                <th style={th}>Purchase bills</th><th style={th}>Purchases total</th>
              </tr></thead>
              <tbody>
                {[...summary.rows, summary.total].map((r) => (
                  <tr key={r.period} style={r.period === 'Total' ? { fontWeight: 700 } : undefined}>
                    <td style={td}>{r.period}</td>
                    <td style={num}>{r.bills > 0
                      ? <button type="button" style={linkButton} onClick={() => void openDocs({ kind: 'sales', title: `Bills · ${r.period}`, from: r.start, to: r.end })}>{r.bills}</button>
                      : 0}</td>
                    <td style={num}>{money(r.salesTaxable)}</td><td style={num}>{money(r.salesGst)}</td><td style={num}>{money(r.salesTotal)}</td>
                    <td style={num}>{r.returns > 0
                      ? <button type="button" style={linkButton} onClick={() => void openDocs({ kind: 'returns', title: `Returns · ${r.period}`, from: r.start, to: r.end })}>{r.returns}</button>
                      : 0}</td>
                    <td style={num}>{money(r.returnsTaxable)}</td><td style={num}>{money(r.netTaxable)}</td>
                    <td style={num}>{r.purchaseBills > 0
                      ? <button type="button" style={linkButton} onClick={() => void openDocs({ kind: 'purchases', title: `Purchase bills · ${r.period}`, from: r.start, to: r.end })}>{r.purchaseBills}</button>
                      : 0}</td>
                    <td style={num}>{money(r.purchaseTotal)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </ScrollBox>
          {summary.rows.length === 0 && <p>No posted records in this period.</p>}
        </>
      )}

      {!loading && itemDimension && items && items.dimension === itemDimension && (
        <>
          <ScopeBox info={items.scopeInfo} />
          <p style={{ fontSize: 12, color: 'var(--rs-neutral-600)' }}>Showing {items.rows.length} of {items.totalRows}.</p>
          <ScrollBox>
            <table style={{ borderCollapse: 'collapse', width: '100%' }}>
              <thead><tr>
                <th style={th}>{itemDimension === 'brand' ? 'Brand' : itemDimension === 'category' ? 'Category' : 'Product'}</th>
                <th style={th}>Bills</th><th style={th}>Sold qty</th><th style={th}>Returned qty</th><th style={th}>Net qty</th>
                <th style={th}>Net value before GST</th>
                {items.scopeInfo.costShown && <><th style={th}>Net cost</th><th style={th}>Margin</th><th style={th}>Margin %</th></>}
              </tr></thead>
              <tbody>
                {items.rows.map((r) => (
                  <tr key={r.key ?? 'none'}>
                    <td style={td}>{r.name}{r.code ? ` (${r.code})` : ''}{r.linesWithoutCost > 0 && items.scopeInfo.costShown ? ` · ${r.linesWithoutCost} line(s) without cost` : ''}</td>
                    <td style={num}><button type="button" style={linkButton} onClick={() => void openDocs(itemFilter(r.key))}>{r.bills}</button></td>
                    <td style={num}>{qty(r.soldQuantity)}</td><td style={num}>{qty(r.returnedQuantity)}</td><td style={num}>{qty(r.netQuantity)}</td>
                    <td style={num}>{money(r.netTaxable)}</td>
                    {items.scopeInfo.costShown && <><td style={num}>{money(r.netCost)}</td><td style={num}>{money(r.margin)}</td><td style={num}>{r.marginPercent === null ? '—' : `${r.marginPercent}%`}</td></>}
                  </tr>
                ))}
                <tr style={{ fontWeight: 700 }}>
                  <td style={td}>Total (all {items.totalRows})</td><td style={num}>{items.total.bills}</td>
                  <td style={num}>{qty(items.total.soldQuantity)}</td><td style={num}>{qty(items.total.returnedQuantity)}</td><td style={num}>{qty(items.total.netQuantity)}</td>
                  <td style={num}>{money(items.total.netTaxable)}</td>
                  {items.scopeInfo.costShown && <><td style={num}>{money(items.total.netCost)}</td><td style={num}>{money(items.total.margin)}</td><td style={num}>{items.total.marginPercent === null ? '—' : `${items.total.marginPercent}%`}</td></>}
                </tr>
              </tbody>
            </table>
          </ScrollBox>
        </>
      )}

      {!loading && tab === 'purchases' && purchases && (
        <>
          <ScopeBox info={purchases.scopeInfo} />
          <ScrollBox>
            <table style={{ borderCollapse: 'collapse', width: '100%' }}>
              <thead><tr><th style={th}>Supplier</th><th style={th}>Bills</th><th style={th}>Before tax</th><th style={th}>Tax</th><th style={th}>Total</th></tr></thead>
              <tbody>
                {purchases.rows.map((r) => (
                  <tr key={r.supplierId}>
                    <td style={td}>{r.supplierName}</td>
                    <td style={num}><button type="button" style={linkButton} onClick={() => void openDocs({ kind: 'purchases', title: `Bills of ${r.supplierName}`, supplierId: r.supplierId })}>{r.bills}</button></td>
                    <td style={num}>{money(r.subTotal)}</td><td style={num}>{money(r.tax)}</td><td style={num}>{money(r.total)}</td>
                  </tr>
                ))}
                <tr style={{ fontWeight: 700 }}>
                  <td style={td}>Total (all {purchases.totalRows})</td><td style={num}>{purchases.total.bills}</td>
                  <td style={num}>{money(purchases.total.subTotal)}</td><td style={num}>{money(purchases.total.tax)}</td><td style={num}>{money(purchases.total.total)}</td>
                </tr>
              </tbody>
            </table>
          </ScrollBox>
        </>
      )}

      {!loading && tab === 'stock' && stock && (
        <>
          <ScopeBox info={stock.scopeInfo} />
          <ScrollBox>
            <table style={{ borderCollapse: 'collapse', width: '100%' }}>
              <thead><tr>
                <th style={th}>{stock.dimension === 'place' ? 'Place' : stock.dimension === 'brand' ? 'Brand' : 'Category'}</th>
                {stock.dimension === 'place' && <th style={th}>Shop</th>}
                <th style={th}>Items</th><th style={th}>Quantity</th><th style={th}>Below zero</th>
                {stock.scopeInfo.costShown && <th style={th}>Value (today's average cost)</th>}
              </tr></thead>
              <tbody>
                {[...stock.rows, stock.total].map((r) => (
                  <tr key={r.key} style={r.key === 'total' ? { fontWeight: 700 } : undefined}>
                    <td style={td}>{r.name}</td>
                    {stock.dimension === 'place' && <td style={td}>{r.shopCode ?? ''}</td>}
                    <td style={num}>{r.items}</td><td style={num}>{qty(r.quantity)}</td><td style={num}>{r.itemsBelowZero}</td>
                    {stock.scopeInfo.costShown && <td style={num}>{money(r.value)}</td>}
                  </tr>
                ))}
              </tbody>
            </table>
          </ScrollBox>
        </>
      )}

      {docFilter && docs && (
        <section aria-label="Documents" style={{ marginTop: 18 }}>
          <h3 style={{ fontSize: 16, margin: '0 0 6px 0' }}>{docFilter.title} · {docs.totalCount} document(s)</h3>
          <p style={{ fontSize: 12, color: 'var(--rs-neutral-600)', margin: '0 0 6px 0' }}>{docs.scopeInfo.dateBasis}</p>
          <ScrollBox>
            <table style={{ borderCollapse: 'collapse', width: '100%' }}>
              <thead><tr><th style={th}>Number</th><th style={th}>Date</th><th style={th}>Shop</th><th style={th}>Party</th><th style={th}>Before tax</th><th style={th}>Tax</th><th style={th}>Total</th></tr></thead>
              <tbody>
                {docs.rows.map((d) => (
                  <tr key={d.id}>
                    <td style={td}><Link to={documentLink(d.kind, d.id)}>{d.number}</Link></td>
                    <td style={td}>{d.date}</td><td style={td}>{shopCode(d.shopId)}</td><td style={td}>{d.party ?? ''}</td>
                    <td style={num}>{money(d.taxable)}</td><td style={num}>{money(d.tax)}</td><td style={num}>{money(d.total)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </ScrollBox>
          <div style={{ display: 'flex', gap: 8, alignItems: 'center', marginTop: 6 }}>
            <button type="button" disabled={docs.page <= 1} onClick={() => void openDocs(docFilter, docs.page - 1)}>Previous</button>
            <span style={{ fontSize: 12 }}>Page {docs.page} of {Math.max(1, Math.ceil(docs.totalCount / docs.pageSize))}</span>
            <button type="button" disabled={docs.page * docs.pageSize >= docs.totalCount} onClick={() => void openDocs(docFilter, docs.page + 1)}>Next</button>
          </div>
        </section>
      )}
    </div>
  );
}
