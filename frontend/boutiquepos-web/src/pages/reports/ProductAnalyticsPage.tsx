// src/pages/reports/ProductAnalyticsPage.tsx
// Phase 6 — Module 6.4: Top/slow products, category & variant performance.
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.

import { useState } from 'react';
import DateRangeFilter from '../../components/reports/DateRangeFilter';
import KpiCard from '../../components/reports/KpiCard';
import ReportTable, { type ReportColumn } from '../../components/reports/ReportTable';
import { productAnalyticsService } from '../../services/reports/reportsService';
import type {
  ProductAnalyticsResponse,
  ProductPerformanceItem,
  CategoryPerformanceItem,
  VariantPerformanceItem,
} from '../../types/reports';

const fmt  = (n: number) =>
  '₹' + n.toLocaleString('en-IN', { minimumFractionDigits: 0 });

// ── Column definitions ────────────────────────────────────────────────────────

const TOP_PRODUCT_COLS: ReportColumn<ProductPerformanceItem>[] = [
  { key: 'productName',    label: 'Product',        align: 'left',  sortable: true },
  { key: 'productCode',    label: 'Code',           align: 'left',  sortable: true },
  { key: 'categoryName',   label: 'Category',       align: 'left',  sortable: true },
  { key: 'netUnitsSold',   label: 'Net Units Sold', align: 'right', sortable: true,
    render: r => <strong>{r.netUnitsSold.toLocaleString('en-IN')}</strong> },
  { key: 'grossRevenue',   label: 'Gross Revenue',  align: 'right', sortable: true,
    render: r => fmt(r.grossRevenue) },
  { key: 'returnValue',    label: 'Returns',        align: 'right', sortable: true,
    render: r => r.returnValue > 0
      ? <span style={{ color: 'var(--rs-danger)' }}>−{fmt(r.returnValue)}</span>
      : <span style={{ color: 'var(--rs-neutral-600)' }}>—</span> },
  { key: 'netRevenue',     label: 'Net Revenue',    align: 'right', sortable: true,
    render: r => <strong style={{ color: 'var(--rs-success)' }}>{fmt(r.netRevenue)}</strong> },
  { key: 'revenueSharePct',label: 'Share %',        align: 'right', sortable: true,
    render: r => `${r.revenueSharePct.toFixed(1)}%` },
];

const SLOW_COLS: ReportColumn<ProductPerformanceItem>[] = [
  { key: 'productName',  label: 'Product',  align: 'left',  sortable: true },
  { key: 'productCode',  label: 'Code',     align: 'left' },
  { key: 'categoryName', label: 'Category', align: 'left',  sortable: true },
  { key: 'unitsSold',    label: 'Units Sold', align: 'right',
    render: () => <span style={{ color: 'var(--rs-neutral-600)' }}>0</span> },
];

const CAT_COLS: ReportColumn<CategoryPerformanceItem>[] = [
  { key: 'categoryName',    label: 'Category',     align: 'left',  sortable: true },
  { key: 'productCount',    label: 'Products',     align: 'right', sortable: true },
  { key: 'unitsSold',       label: 'Units Sold',   align: 'right', sortable: true,
    render: r => r.unitsSold.toLocaleString('en-IN') },
  { key: 'grossRevenue',    label: 'Gross Revenue',align: 'right', sortable: true,
    render: r => fmt(r.grossRevenue) },
  { key: 'netRevenue',      label: 'Net Revenue',  align: 'right', sortable: true,
    render: r => <strong>{fmt(r.netRevenue)}</strong> },
  { key: 'revenueSharePct', label: 'Share %',      align: 'right', sortable: true,
    render: r => `${r.revenueSharePct.toFixed(1)}%` },
];

const VARIANT_COLS: ReportColumn<VariantPerformanceItem>[] = [
  { key: 'productName',  label: 'Product', align: 'left', sortable: true },
  { key: 'sku',          label: 'SKU',     align: 'left', sortable: true },
  {
    key: 'variant', label: 'Variant', align: 'left',
    render: r => [r.size, r.color].filter(Boolean).join(' / ') || '—',
  },
  { key: 'netUnitsSold', label: 'Net Units', align: 'right', sortable: true,
    render: r => r.netUnitsSold.toLocaleString('en-IN') },
  { key: 'netRevenue',   label: 'Net Revenue', align: 'right', sortable: true,
    render: r => <strong>{fmt(r.netRevenue)}</strong> },
];

// ── Page ─────────────────────────────────────────────────────────────────────

type Tab = 'top' | 'slow' | 'category' | 'variant';

export default function ProductAnalyticsPage() {
  const [data,    setData   ] = useState<ProductAnalyticsResponse | null>(null);
  const [loading, setLoading] = useState(false);
  const [error,   setError  ] = useState('');
  const [tab,     setTab    ] = useState<Tab>('top');

  const load = async (fromDate: string, toDate: string) => {
    setLoading(true);
    setError('');
    try {
      const result = await productAnalyticsService.getAnalytics({ fromDate, toDate, topN: 20 });
      setData(result);
    } catch {
      setError('Failed to load product analytics. Please try again.');
    } finally {
      setLoading(false);
    }
  };

  const tabStyle = (active: boolean): React.CSSProperties => ({
    padding: '7px 18px', borderRadius: 'var(--rs-radius)', fontSize: '13px', fontWeight: 500,
    border: 'none', cursor: 'pointer',
    background: active ? 'var(--rs-primary)' : 'var(--rs-neutral-100)',
    color:      active ? 'var(--rs-white)'    : 'var(--rs-neutral-900)',
  });

  const totalRevenue = data?.topProducts.reduce((s, p) => s + p.grossRevenue, 0) ?? 0;
  const totalUnits   = data?.topProducts.reduce((s, p) => s + p.netUnitsSold, 0) ?? 0;

  return (
    <div style={{ padding: '32px', maxWidth: '1200px' }}>
      <h2 style={{ fontSize: '22px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: '0 0 6px 0' }}>
        Product Analytics
      </h2>
      <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '0 0 24px 0' }}>
        Sales performance by product, category and variant. Returns are deducted in net figures.
      </p>

      <DateRangeFilter onApply={load} loading={loading} />

      {error && (
        <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)',
                      padding: '12px 16px', color: 'var(--rs-danger)', marginBottom: '20px' }}>
          {error}
        </div>
      )}

      {data && (
        <>
          {/* Summary KPIs */}
          <div style={{ display: 'grid', gap: '14px',
                        gridTemplateColumns: 'repeat(auto-fill, minmax(180px, 1fr))',
                        marginBottom: '28px' }}>
            <KpiCard title="Top Products (period)" value={data.topProducts.length} accent="var(--rs-primary)" />
            <KpiCard title="Slow Movers" value={data.slowProducts.length} accent="var(--rs-warning)" />
            <KpiCard title="Categories Active" value={data.categoryPerformance.length} accent="var(--rs-info)" />
            <KpiCard title="Net Revenue (top)"  value={fmt(totalRevenue)}   accent="var(--rs-success)" />
            <KpiCard title="Net Units Sold"     value={totalUnits.toLocaleString('en-IN')} accent="var(--rs-accent)" />
          </div>

          {/* Tab selector */}
          <div style={{ display: 'flex', gap: '8px', marginBottom: '20px' }}>
            <button style={tabStyle(tab === 'top')}      onClick={() => setTab('top')}>Top Products</button>
            <button style={tabStyle(tab === 'slow')}     onClick={() => setTab('slow')}>Slow Movers</button>
            <button style={tabStyle(tab === 'category')} onClick={() => setTab('category')}>By Category</button>
            <button style={tabStyle(tab === 'variant')}  onClick={() => setTab('variant')}>By Variant</button>
          </div>

          {tab === 'top' && (
            <ReportTable
              columns={TOP_PRODUCT_COLS}
              rows={data.topProducts}
              rowKey={r => r.productId}
              emptyMessage="No products sold in the selected period."
            />
          )}

          {tab === 'slow' && (
            <>
              <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', marginBottom: '12px' }}>
                Active products with zero sales in the selected period.
              </p>
              <ReportTable
                columns={SLOW_COLS}
                rows={data.slowProducts}
                rowKey={r => r.productId}
                emptyMessage="All active products had at least one sale in this period."
              />
            </>
          )}

          {tab === 'category' && (
            <ReportTable
              columns={CAT_COLS}
              rows={data.categoryPerformance}
              rowKey={r => r.categoryId}
              emptyMessage="No category data for the selected period."
            />
          )}

          {tab === 'variant' && (
            <ReportTable
              columns={VARIANT_COLS}
              rows={data.variantPerformance}
              rowKey={r => r.productVariantId}
              emptyMessage="No variant data for the selected period."
            />
          )}
        </>
      )}
    </div>
  );
}