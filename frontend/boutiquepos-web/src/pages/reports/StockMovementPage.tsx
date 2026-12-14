// src/pages/reports/StockMovementPage.tsx
// Phase 6 — Module 6.3: Per-variant stock movement within a date range.
// Reads InventoryLedger entries (written by Phases 2, 3, 5).
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.

import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import DateRangeFilter from '../../components/reports/DateRangeFilter';
import ReportTable, { type ReportColumn } from '../../components/reports/ReportTable';
import { inventoryReportService } from '../../services/reports/reportsService';
import type { StockMovementSummaryItem } from '../../types/reports';

const COLS: ReportColumn<StockMovementSummaryItem>[] = [
  { key: 'productName',      label: 'Product',      align: 'left',  sortable: true },
  { key: 'sku',              label: 'SKU',           align: 'left',  sortable: true },
  {
    key: 'variant', label: 'Variant', align: 'left',
    render: r => [r.size, r.color].filter(Boolean).join(' / ') || '—',
  },
  { key: 'categoryName',     label: 'Category',     align: 'left',  sortable: true },
  { key: 'unitsStockIn',     label: 'Stock In',     align: 'right', sortable: true,
    render: r => <span style={{ color: 'var(--rs-success)', fontWeight: 500 }}>+{r.unitsStockIn}</span> },
  { key: 'unitsAdjusted',    label: 'Adjusted',     align: 'right', sortable: true,
    render: r => {
      const sign = r.unitsAdjusted >= 0 ? '+' : '';
      const color = r.unitsAdjusted >= 0 ? 'var(--rs-info)' : 'var(--rs-warning)';
      return <span style={{ color, fontWeight: 500 }}>{sign}{r.unitsAdjusted}</span>;
    }},
  { key: 'unitsSoldOut',     label: 'Sold Out',     align: 'right', sortable: true,
    render: r => <span style={{ color: 'var(--rs-danger)', fontWeight: 500 }}>−{r.unitsSoldOut}</span> },
  { key: 'unitsReturnedIn',  label: 'Returned In',  align: 'right', sortable: true,
    render: r => <span style={{ color: 'var(--rs-accent)', fontWeight: 500 }}>+{r.unitsReturnedIn}</span> },
  { key: 'netMovement',      label: 'Net Movement', align: 'right', sortable: true,
    render: r => {
      const sign = r.netMovement >= 0 ? '+' : '';
      const color = r.netMovement >= 0 ? 'var(--rs-neutral-900)' : 'var(--rs-danger)';
      return <strong style={{ color }}>{sign}{r.netMovement}</strong>;
    }},
  { key: 'currentStockOnHand', label: 'On Hand Now', align: 'right', sortable: true,
    render: r => <strong>{r.currentStockOnHand}</strong> },
];

export default function StockMovementPage() {
  const navigate = useNavigate();
  const [items,   setItems  ] = useState<StockMovementSummaryItem[]>([]);
  const [search,  setSearch ] = useState('');
  const [loading, setLoading] = useState(false);
  const [error,   setError  ] = useState('');
  const [loaded,  setLoaded ] = useState(false);

  const load = async (fromDate: string, toDate: string) => {
    setLoading(true);
    setError('');
    try {
      const data = await inventoryReportService.getStockMovement({ fromDate, toDate });
      setItems(data.items);
      setLoaded(true);
    } catch {
      setError('Failed to load stock movement data. Please try again.');
    } finally {
      setLoading(false);
    }
  };

  const filtered = items.filter(i =>
    i.productName.toLowerCase().includes(search.toLowerCase()) ||
    i.sku.toLowerCase().includes(search.toLowerCase()) ||
    i.categoryName.toLowerCase().includes(search.toLowerCase())
  );

  return (
    <div style={{ padding: '32px', maxWidth: '1300px' }}>
      <button
        onClick={() => navigate('/reports/inventory')}
        style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', background: 'none',
                 border: 'none', cursor: 'pointer', padding: 0, marginBottom: '16px' }}
      >
        ← Back to inventory reports
      </button>

      <h2 style={{ fontSize: '22px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: '0 0 6px 0' }}>
        Stock Movement Summary
      </h2>
      <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '0 0 24px 0' }}>
        Aggregated ledger view: stock-in, adjustments, sales deductions and return reversals per variant.
      </p>

      <DateRangeFilter onApply={load} loading={loading} />

      {error && (
        <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)',
                      padding: '12px 16px', color: 'var(--rs-danger)', marginBottom: '20px' }}>
          {error}
        </div>
      )}

      {loaded && (
        <>
          <input
            placeholder="Search product, SKU or category…"
            value={search}
            onChange={e => setSearch(e.target.value)}
            style={{
              border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '8px 14px',
              fontSize: '14px', width: '300px', marginBottom: '16px', outline: 'none',
              background: 'var(--rs-white)', color: 'var(--rs-neutral-900)',
            }}
          />
          <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '0 0 12px 0' }}>
            {filtered.length} variant{filtered.length !== 1 ? 's' : ''} shown
          </p>
          <ReportTable
            columns={COLS}
            rows={filtered}
            rowKey={r => r.productVariantId}
            emptyMessage="No stock movement found for the selected period."
          />
        </>
      )}
    </div>
  );
}