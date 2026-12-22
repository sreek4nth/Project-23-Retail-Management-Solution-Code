// src/pages/reports/CustomerBalancesReportPage.tsx
// C4 follow-up: backend endpoint existed, no screen. Owner-only.
// Point-in-time snapshot (AsOfUtc) - no date range, just a refresh.

import { useCallback, useEffect, useState } from 'react';
import KpiCard from '../../components/reports/KpiCard';
import ReportTable, { type ReportColumn } from '../../components/reports/ReportTable';
import { customerBalancesReportService } from '../../services/reports/reportsService';
import type { CustomerBalancesReport, CustomerBalanceRow } from '../../types/reports';
import { getApiError } from '../../api/apiError';
import ExportCsvButton from '../../components/reports/ExportCsvButton';
import EntityTotals from '../../components/reports/EntityTotals';

const fmt = (n: number | null) =>
  n === null ? '—' : '₹' + n.toLocaleString('en-IN', { minimumFractionDigits: 2 });

const COLS: ReportColumn<CustomerBalanceRow>[] = [
  { key: 'name', label: 'Customer', align: 'left', sortable: true },
  { key: 'mobileNumber', label: 'Mobile', align: 'left' },
  { key: 'postedBalance', label: 'Posted Balance', align: 'right', sortable: true, render: r => fmt(r.postedBalance) },
  { key: 'pendingAuthorized', label: 'Pending Authorized', align: 'right', sortable: true, render: r => fmt(r.pendingAuthorized) },
  { key: 'approvedLimit', label: 'Approved Limit', align: 'right', sortable: true, render: r => fmt(r.approvedLimit) },
  { key: 'overLimit', label: 'Over Limit', align: 'center', render: r => r.overLimit ? '⚠️ Yes' : 'No' },
  { key: 'unagedBalance', label: 'Unaged', align: 'right', sortable: true, render: r => fmt(r.unagedBalance) },
  { key: 'age0To30', label: '0–30d', align: 'right', render: r => fmt(r.age0To30) },
  { key: 'age31To60', label: '31–60d', align: 'right', render: r => fmt(r.age31To60) },
  { key: 'age61To90', label: '61–90d', align: 'right', render: r => fmt(r.age61To90) },
  { key: 'age90Plus', label: '90d+', align: 'right', render: r => fmt(r.age90Plus) },
];

export default function CustomerBalancesReportPage() {
  const [report, setReport] = useState<CustomerBalancesReport | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const [entityId, setEntityId] = useState<string | null>(null);   // W4 slice 1: null = consolidated
  const [consolidated, setConsolidated] = useState<{ total: number; entities: NonNullable<typeof report>['entities'] } | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError('');
    try {
      const data = await customerBalancesReportService.getReport(entityId);
      setReport(data);
      if (!entityId) setConsolidated({ total: data.totalPostedBalance, entities: data.entities ?? [] });
    } catch (err) {
      setError(getApiError(err, 'Failed to load customer balances.').message);
    } finally {
      setLoading(false);
    }
  }, [entityId]);

  useEffect(() => { void load(); }, [load]);

  return (
    <div style={{ padding: '32px', maxWidth: '1300px' }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start' }}>
        <div>
          <h2 style={{ fontSize: '22px', fontWeight: 700, color: 'var(--rs-neutral-900)', margin: '0 0 6px 0' }}>
            Customer Balances
          </h2>
          {report && (
            <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)', margin: '0 0 24px 0' }}>
              As of {new Date(report.asOfUtc).toLocaleString()}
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
        <ExportCsvButton path="/reports/customer-balances" fallbackFileName="customer-balances.csv" disabled={!report} />
      </div>

      {error && (
        <div style={{ background: 'var(--rs-danger-bg)', border: '1px solid var(--rs-danger)', borderRadius: 'var(--rs-radius)',
                      padding: '12px 16px', color: 'var(--rs-danger)', marginBottom: '20px' }}>
          {error}
        </div>
      )}

      {consolidated && (
        <EntityTotals entities={consolidated.entities ?? []} consolidated={consolidated.total} selected={entityId} onSelect={setEntityId} />
      )}

      {report && (
        <>
          <div style={{ display: 'grid', gap: '14px', gridTemplateColumns: 'repeat(auto-fill, minmax(200px, 1fr))', marginBottom: '20px' }}>
            <KpiCard title="Total Posted Balance" value={fmt(report.totalPostedBalance)} accent="var(--rs-danger)" />
            <KpiCard title="Total Pending Authorized" value={fmt(report.totalPendingAuthorized)} />
          </div>
          <ReportTable columns={COLS} rows={report.rows} rowKey={r => r.customerId} />
          <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', marginTop: '12px' }}>{report.basis}</p>
        </>
      )}
    </div>
  );
}
