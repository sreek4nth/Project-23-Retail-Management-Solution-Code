// src/pages/reports/MarginReportPage.tsx
// C4 follow-up: backend has existed since Phase 6/C4; this screen never did.
// Owner-only (matches ReportsController's class-level RequireOwner policy).

import { useState } from 'react';
import DateRangeFilter from '../../components/reports/DateRangeFilter';
import KpiCard from '../../components/reports/KpiCard';
import { marginReportService } from '../../services/reports/reportsService';
import type { MarginReport } from '../../types/reports';
import { getApiError } from '../../api/apiError';
import ExportCsvButton from '../../components/reports/ExportCsvButton';

const fmt = (n: number | null) =>
  n === null ? '—' : '₹' + n.toLocaleString('en-IN', { minimumFractionDigits: 2 });

export default function MarginReportPage() {
  const [report, setReport] = useState<MarginReport | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');
  // C4 final run (E.4): range of the report on screen, for the CSV export.
  const [range, setRange] = useState<{ fromDate: string; toDate: string } | null>(null);

  const load = async (fromDate: string, toDate: string) => {
    setLoading(true);
    setError('');
    try {
      setReport(await marginReportService.getReport({ fromDate, toDate }));
      setRange({ fromDate, toDate });
    } catch (err) {
      setError(getApiError(err, 'Failed to load the margin report.').message);
    } finally {
      setLoading(false);
    }
  };

  const kpiGrid: React.CSSProperties = {
    display: 'grid', gap: '14px',
    gridTemplateColumns: 'repeat(auto-fill, minmax(200px, 1fr))',
    marginBottom: '20px',
  };

  return (
    <div style={{ padding: '32px', maxWidth: '1000px' }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start' }}>
        <h2 style={{ fontSize: '22px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: '0 0 6px 0' }}>
          Margin Report
        </h2>
        <ExportCsvButton path="/reports/margin" params={range ?? undefined} fallbackFileName="margin.csv" disabled={!report || !range} />
      </div>
      <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '0 0 24px 0' }}>
        Tax-exclusive sale/return snapshots, attributed by business date. Exchanges and lines with
        unknown cost or taxable-return values are reported separately rather than estimated.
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
          <div style={kpiGrid}>
            <KpiCard title="Net Taxable Revenue" value={fmt(report.netTaxableRevenue)} />
            <KpiCard title="Known-Cost Revenue" value={fmt(report.knownCostTaxableRevenue)} />
            <KpiCard title="Known Cost of Goods Sold" value={fmt(report.knownCostOfGoodsSold)} />
            <KpiCard title="Known-Cost Margin" value={fmt(report.knownCostMargin)} accent="var(--rs-success)" />
            <KpiCard title="Total Margin" value={fmt(report.totalMargin)} accent="var(--rs-success)" />
          </div>

          <div style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '16px', marginBottom: '16px' }}>
            <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: 0 }}>
              <strong>Basis:</strong> {report.basis}
            </p>
            <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '8px 0 0 0' }}>
              <strong>Exchanges:</strong> {report.exchangeNote}
            </p>
          </div>

          <div style={{ display: 'flex', gap: '24px', fontSize: '13px', color: 'var(--rs-neutral-600)' }}>
            <span>Lines with unknown cost: <strong>{report.unknownCostLineCount}</strong></span>
            <span>Returns with unknown taxable snapshot: <strong>{report.unknownTaxableReturnLineCount}</strong></span>
            <span>Exchanges excluded: <strong>{report.excludedExchangeCount}</strong></span>
          </div>

          {(report.totalMargin === null || report.netTaxableRevenue === null) && (
            <div style={{ marginTop: '16px', background: 'var(--rs-warning-bg, #fff8e1)', border: '1px solid var(--rs-warning, #f0ad4e)',
                          borderRadius: 'var(--rs-radius)', padding: '12px 16px', fontSize: '13px', color: 'var(--rs-neutral-900)' }}>
              {/* C4 final run (B.12): the backend also blanks Total margin when any line has an
                  unknown cost (GetMarginReport_Handler.totalMarginIsComplete); the text named only
                  the return and exchange reasons. */}
              Total margin is blank because at least one line in this range has an unknown cost, a return
              has an unknown taxable snapshot, or an exchange was excluded. This is not estimated — see the counts above.
            </div>
          )}
        </>
      )}
    </div>
  );
}
