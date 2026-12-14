// src/pages/reports/InventoryValuationReportPage.tsx
// C4 final run (B.12): backend report GET /api/reports/inventory-valuation existed
// (ADR-006 D3.4 - sellable stock x weighted-average cost, damaged/quarantined/
// written-off valued separately, unknown cost not estimated) with no screen; the
// older Inventory -> Valuation page values at the catalog cost price instead.
// Owner-only, point-in-time snapshot - no date range, just a refresh.

import { useCallback, useEffect, useState } from 'react';
import KpiCard from '../../components/reports/KpiCard';
import ReportTable, { type ReportColumn } from '../../components/reports/ReportTable';
import { inventoryValuationReportService } from '../../services/reports/reportsService';
import type { InventoryValuationReport, InventoryValuationRow } from '../../types/reports';
import { getApiError } from '../../api/apiError';
import ExportCsvButton from '../../components/reports/ExportCsvButton';

const fmt = (n: number) => '₹' + n.toLocaleString('en-IN', { minimumFractionDigits: 2 });
const fmtOpt = (n: number | null | undefined) => (n === null || n === undefined ? '— (cost unknown)' : fmt(n));
const qty = (n: number) => n.toLocaleString('en-IN', { maximumFractionDigits: 3 });

const COLS: ReportColumn<InventoryValuationRow>[] = [
  { key: 'sku', label: 'SKU', align: 'left', sortable: true },
  { key: 'productName', label: 'Product', align: 'left', sortable: true },
  { key: 'sellableQuantity', label: 'Sellable Qty', align: 'right', sortable: true, render: r => qty(r.sellableQuantity) },
  { key: 'averageCost', label: 'Avg Cost', align: 'right', render: r => fmtOpt(r.averageCost) },
  { key: 'sellableValue', label: 'Sellable Value', align: 'right', render: r => <strong>{r.sellableQuantity === 0 ? '—' : fmtOpt(r.sellableValue)}</strong> },
  { key: 'damagedQuantity', label: 'Damaged', align: 'right', render: r => qty(r.damagedQuantity) },
  { key: 'quarantinedQuantity', label: 'Quarantined', align: 'right', render: r => qty(r.quarantinedQuantity) },
  { key: 'writtenOffQuantity', label: 'Written Off', align: 'right', render: r => qty(r.writtenOffQuantity) },
  { key: 'writtenOffValue', label: 'Written-Off Value', align: 'right', render: r => (r.writtenOffQuantity === 0 ? '—' : fmtOpt(r.writtenOffValue)) },
];

export default function InventoryValuationReportPage() {
  const [report, setReport] = useState<InventoryValuationReport | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');

  const load = useCallback(async () => {
    setLoading(true);
    setError('');
    try {
      const data = await inventoryValuationReportService.getReport();
      if (!data || !Array.isArray(data.rows)) {
        setError('Inventory valuation is not available from the server.');
        return;
      }
      setReport(data);
    } catch (err) {
      setError(getApiError(err, 'Failed to load inventory valuation.').message);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  return (
    <div style={{ padding: '32px', maxWidth: '1200px' }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start' }}>
        <div>
          <h2 style={{ fontSize: '22px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: '0 0 6px 0' }}>
            Inventory Valuation
          </h2>
          {report && (
            <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '0 0 24px 0' }}>
              As of {new Date(report.asOfUtc).toLocaleString()} · weighted-average cost
            </p>
          )}
        </div>
        <button onClick={load} disabled={loading} style={{
          background: 'var(--rs-neutral-100)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)',
          padding: '8px 16px', fontSize: '13px', cursor: loading ? 'not-allowed' : 'pointer',
        }}>
          {loading ? 'Loading…' : 'Refresh'}
        </button>
        {/* C4 final run (E.4): server-side CSV export */}
        <ExportCsvButton path="/reports/inventory-valuation" fallbackFileName="inventory-valuation.csv" disabled={!report} />
      </div>

      {error && (
        <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)',
                      padding: '12px 16px', color: 'var(--rs-danger)', marginBottom: '20px' }}>
          {error}
        </div>
      )}

      {report && (
        <>
          <div style={{ display: 'grid', gap: '14px', gridTemplateColumns: 'repeat(auto-fill, minmax(200px, 1fr))', marginBottom: '20px' }}>
            <KpiCard title="Sellable Stock Value" value={fmt(report.totalSellableValue)} accent="var(--rs-success)" />
            <KpiCard title="Damaged Value" value={fmt(report.totalDamagedValue)} />
            <KpiCard title="Quarantined Value" value={fmt(report.totalQuarantinedValue)} />
            <KpiCard title="Written-Off Value" value={fmt(report.totalWrittenOffValue)} />
          </div>
          <ReportTable columns={COLS} rows={report.rows} rowKey={r => r.productVariantId} />
          <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', marginTop: '12px' }}>{report.basis}</p>
          <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', marginTop: '4px' }} data-testid="valuation-unknown-count">
            Rows with unknown cost (not valued, not estimated): <strong>{report.unknownCostRowCount}</strong>
          </p>
        </>
      )}
    </div>
  );
}
