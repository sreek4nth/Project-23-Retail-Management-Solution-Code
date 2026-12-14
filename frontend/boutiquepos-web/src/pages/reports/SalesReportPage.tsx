// src/pages/reports/SalesReportPage.tsx
// Phase 6 — Module 6.2: Invoice-based sales report.
// Phase 10 UI/UX: colors switched to design tokens. Logic unchanged.

import { useState } from 'react';
import DateRangeFilter from '../../components/reports/DateRangeFilter';
import KpiCard from '../../components/reports/KpiCard';
import ReportTable, { type ReportColumn } from '../../components/reports/ReportTable';
import { salesReportService } from '../../services/reports/reportsService';
import type { SalesReport, SalesReportPeriodRow } from '../../types/reports';

const fmt  = (n: number) =>
  '₹' + n.toLocaleString('en-IN', { minimumFractionDigits: 2 });
const fmtN = (n: number) => n.toLocaleString('en-IN');

const PERIOD_COLS: ReportColumn<SalesReportPeriodRow>[] = [
  { key: 'periodLabel',   label: 'Period',    align: 'left',  sortable: true },
  { key: 'invoiceCount',  label: 'Invoices',  align: 'right', sortable: true,
    render: r => fmtN(r.invoiceCount) },
  { key: 'grossRevenue',  label: 'Gross',     align: 'right', sortable: true,
    render: r => fmt(r.grossRevenue) },
  { key: 'totalDiscount', label: 'Discount',  align: 'right', sortable: true,
    render: r => fmt(r.totalDiscount) },
  { key: 'totalTax',      label: 'Tax',       align: 'right', sortable: true,
    render: r => fmt(r.totalTax) },
  { key: 'returnValue',   label: 'Returns',   align: 'right', sortable: true,
    render: r => fmt(r.returnValue) },
  { key: 'netSales',      label: 'Net Sales', align: 'right', sortable: true,
    render: r => <strong>{fmt(r.netSales)}</strong> },
];

export default function SalesReportPage() {
  const [report,  setReport ] = useState<SalesReport | null>(null);
  const [loading, setLoading] = useState(false);
  const [error,   setError  ] = useState('');
  const [groupBy, setGroupBy] = useState<'Daily' | 'Weekly' | 'Monthly'>('Daily');

  const load = async (fromDate: string, toDate: string) => {
    setLoading(true);
    setError('');
    try {
      const data = await salesReportService.getReport({ fromDate, toDate, groupBy });
      setReport(data);
    } catch {
      setError('Failed to load sales report. Please try again.');
    } finally {
      setLoading(false);
    }
  };

  const tabStyle = (active: boolean): React.CSSProperties => ({
    padding: '6px 16px', borderRadius: 'var(--rs-radius)', fontSize: '13px', fontWeight: 500,
    border: 'none', cursor: 'pointer',
    background: active ? 'var(--rs-primary)' : 'var(--rs-neutral-100)',
    color:      active ? 'var(--rs-white)'    : 'var(--rs-neutral-900)',
  });

  const kpiGrid: React.CSSProperties = {
    display: 'grid', gap: '14px',
    gridTemplateColumns: 'repeat(auto-fill, minmax(180px, 1fr))',
    marginBottom: '28px',
  };

  return (
    <div style={{ padding: '32px', maxWidth: '1200px' }}>
      <h2 style={{ fontSize: '22px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: '0 0 6px 0' }}>
        Sales Report
      </h2>
      <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '0 0 24px 0' }}>
        Invoice-based report. Returns are deducted in Net Sales.
      </p>

      {/* Group-by selector */}
      <div style={{ display: 'flex', gap: '8px', marginBottom: '16px' }}>
        {(['Daily', 'Weekly', 'Monthly'] as const).map(g => (
          <button key={g} style={tabStyle(groupBy === g)} onClick={() => setGroupBy(g)}>{g}</button>
        ))}
      </div>

      <DateRangeFilter onApply={load} loading={loading} />

      {error && (
        <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)',
                      padding: '12px 16px', color: 'var(--rs-danger)', marginBottom: '20px' }}>
          {error}
        </div>
      )}

      {report && (
        <>
          {/* KPI summary */}
          <div style={kpiGrid}>
            <KpiCard title="Invoices"    value={fmtN(report.invoiceCount)}  accent="var(--rs-primary)" />
            <KpiCard title="Gross Sales" value={fmt(report.grossRevenue)}   accent="var(--rs-info)" />
            <KpiCard title="Discount"    value={fmt(report.totalDiscount)}  accent="var(--rs-warning)" />
            <KpiCard title="Tax"         value={fmt(report.totalTax)}       accent="var(--rs-accent)" />
            <KpiCard title="Returns"     value={fmt(report.returnValue)}
                     subValue={`${report.returnCount} returns`}             accent="var(--rs-danger)" />
            <KpiCard title="Net Sales"   value={fmt(report.netSales)}       accent="var(--rs-success)" />
          </div>

          {/* Payment mode split */}
          {report.paymentSplit.length > 0 && (
            <div style={{ marginBottom: '28px' }}>
              <h3 style={{ fontSize: '14px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: '0 0 12px 0' }}>
                Payment Mode Split
              </h3>
              <div style={{ display: 'flex', gap: '12px', flexWrap: 'wrap' }}>
                {report.paymentSplit.map(ps => (
                  <div key={ps.paymentMode} style={{
                    background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)',
                    padding: '14px 20px', minWidth: '140px',
                  }}>
                    <div style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', marginBottom: '6px' }}>{ps.paymentMode}</div>
                    <div style={{ fontSize: '18px', fontWeight: 700, color: 'var(--rs-neutral-900)' }}>{fmt(ps.amount)}</div>
                    <div style={{ fontSize: '12px', color: 'var(--rs-neutral-600)' }}>{ps.count} transactions</div>
                  </div>
                ))}
              </div>
            </div>
          )}

          {/* Period breakdown */}
          <h3 style={{ fontSize: '14px', fontWeight: 600, color: 'var(--rs-neutral-900)', margin: '0 0 12px 0' }}>
            Period Breakdown
          </h3>
          <ReportTable
            columns={PERIOD_COLS}
            rows={report.periodBreakdown}
            rowKey={r => r.periodLabel}
            emptyMessage="No sales found for the selected period."
          />
        </>
      )}
    </div>
  );
}