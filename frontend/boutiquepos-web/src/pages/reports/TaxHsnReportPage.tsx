// src/pages/reports/TaxHsnReportPage.tsx
// C4 follow-up: backend endpoint existed, no screen. Owner-only.

import { useState } from 'react';
import DateRangeFilter from '../../components/reports/DateRangeFilter';
import KpiCard from '../../components/reports/KpiCard';
import ReportTable, { type ReportColumn } from '../../components/reports/ReportTable';
import { taxHsnReportService } from '../../services/reports/reportsService';
import type { TaxHsnReport, TaxHsnRow } from '../../types/reports';
import { getApiError } from '../../api/apiError';
import ExportCsvButton from '../../components/reports/ExportCsvButton';

const fmt = (n: number) => '₹' + n.toLocaleString('en-IN', { minimumFractionDigits: 2 });
const fmtQty = (n: number) => n.toLocaleString('en-IN', { maximumFractionDigits: 3 });

const COLS: ReportColumn<TaxHsnRow>[] = [
  { key: 'hsnCode', label: 'HSN Code', align: 'left', sortable: true },
  { key: 'gstRate', label: 'GST Rate', align: 'right', sortable: true, render: r => `${r.gstRate}%` },
  { key: 'quantity', label: 'Quantity', align: 'right', sortable: true, render: r => fmtQty(r.quantity) },
  { key: 'lineCount', label: 'Lines', align: 'right', sortable: true },
  { key: 'taxableAmount', label: 'Taxable Amount', align: 'right', sortable: true, render: r => fmt(r.taxableAmount) },
  { key: 'gstAmount', label: 'GST Amount', align: 'right', sortable: true, render: r => fmt(r.gstAmount) },
  { key: 'lineAmount', label: 'Line Amount', align: 'right', sortable: true, render: r => <strong>{fmt(r.lineAmount)}</strong> },
];

export default function TaxHsnReportPage() {
  const [report, setReport] = useState<TaxHsnReport | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');
  // C4 final run (E.4): range of the report on screen, for the CSV export.
  const [range, setRange] = useState<{ fromDate: string; toDate: string } | null>(null);

  const load = async (fromDate: string, toDate: string) => {
    setLoading(true);
    setError('');
    try {
      setReport(await taxHsnReportService.getReport({ fromDate, toDate }));
      setRange({ fromDate, toDate });
    } catch (err) {
      setError(getApiError(err, 'Failed to load the Tax/HSN report.').message);
    } finally {
      setLoading(false);
    }
  };

  return (
    <div style={{ padding: '32px', maxWidth: '1100px' }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start' }}>
        <h2 style={{ fontSize: '22px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: '0 0 6px 0' }}>
          Tax / HSN Report
        </h2>
        <ExportCsvButton path="/reports/tax-hsn" params={range ?? undefined} fallbackFileName="tax-hsn.csv" disabled={!report || !range} />
      </div>
      <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '0 0 24px 0' }}>
        Posted sales less sale returns, by business date.
      </p>

      <DateRangeFilter onApply={load} loading={loading} />

      {error && (
        <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)',
                      padding: '12px 16px', color: 'var(--rs-danger)', marginBottom: '20px' }}>
          {error}
        </div>
      )}

      {report && (
        <>
          <div style={{ display: 'grid', gap: '14px', gridTemplateColumns: 'repeat(auto-fill, minmax(180px, 1fr))', marginBottom: '20px' }}>
            <KpiCard title="Total Taxable Amount" value={fmt(report.totalTaxableAmount)} />
            <KpiCard title="Total GST Amount" value={fmt(report.totalGstAmount)} />
            <KpiCard title="Total Line Amount" value={fmt(report.totalLineAmount)} accent="var(--rs-success)" />
          </div>
          <ReportTable columns={COLS} rows={report.rows} rowKey={r => r.hsnCode + '-' + r.gstRate} />
          <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', marginTop: '12px' }}>{report.basis}</p>
          <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', marginTop: '4px' }} data-testid="tax-return-counts">
            Return lines netted: <strong>{report.returnLineCount ?? 0}</strong>
            {' · '}Return lines without tax snapshot (not netted): <strong>{report.unknownTaxReturnLineCount ?? 0}</strong>
            {' · '}Exchanges excluded: <strong>{report.excludedExchangeCount ?? 0}</strong>
          </p>
        </>
      )}
    </div>
  );
}
