// W5 slice 4 (W5-04; NR-24): receipts of catalog import / export jobs (owner or manager). Each job shows who ran it,
// when, how long it took, the counts, and for an import the rows not imported with the reason (rejection log, also as
// a safe CSV). Jobs run one at a time; billing is never blocked by them.
import { useEffect, useState } from 'react';
import { useAuth } from '../../auth/useAuth';
import { getApiError } from '../../api/apiError';
import { DeniedNotice, LoadingNotice, ScrollBox } from '../../components/common/StateNotices';
import ExportCsvButton from '../../components/reports/ExportCsvButton';
import { bulkJobsService } from '../../services/catalog/importService';
import type { BulkJobDetail, BulkJobItem } from '../../types/catalogImport';

const th: React.CSSProperties = { textAlign: 'left', padding: '6px 8px', borderBottom: '1px solid var(--rs-neutral-300)', fontSize: 12, whiteSpace: 'nowrap' };
const td: React.CSSProperties = { padding: '6px 8px', borderBottom: '1px solid var(--rs-neutral-200)', fontSize: 13, verticalAlign: 'top' };

export default function BulkJobsPage() {
  const { user } = useAuth();
  const allowed = ['BoutiqueOwner', 'SuperAdmin', 'StoreManager'].includes(user?.role ?? '');
  const [jobs, setJobs] = useState<BulkJobItem[] | null>(null);
  const [detail, setDetail] = useState<BulkJobDetail | null>(null);
  const [error, setError] = useState('');

  const load = () => {
    setError('');
    bulkJobsService.list().then(setJobs).catch((err) => setError(getApiError(err, 'Could not load the jobs.').message));
  };
  useEffect(() => { if (allowed) load(); }, [allowed]);

  const open = async (jobId: string) => {
    try {
      setDetail(await bulkJobsService.get(jobId));
    } catch (err) {
      setError(getApiError(err, 'Could not load the job.').message);
    }
  };

  if (!allowed) return <DeniedNotice message="Import / export jobs are for an owner or a manager." />;

  return (
    <div style={{ padding: 24, maxWidth: 1200 }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
        <h2 style={{ fontSize: 22, fontWeight: 700, margin: '0 0 4px 0' }}>Import / export jobs</h2>
        <button type="button" onClick={load}>Refresh</button>
      </div>
      <p style={{ fontSize: 13, color: 'var(--rs-neutral-600)', margin: '0 0 12px 0' }}>
        One job runs at a time; a second one is refused until the first finishes. Billing is not blocked by a job.
      </p>
      {error && <div role="alert" style={{ color: 'var(--rs-danger)', margin: '8px 0' }}>{error}</div>}
      {!jobs && !error && <LoadingNotice what="the jobs" />}
      {jobs && jobs.length === 0 && <p>No import or export has been run yet.</p>}
      {jobs && jobs.length > 0 && (
        <ScrollBox>
          <table style={{ borderCollapse: 'collapse', width: '100%' }}>
            <thead><tr>
              <th style={th}>Started</th><th style={th}>Job</th><th style={th}>Status</th><th style={th}>By</th>
              <th style={th}>Rows</th><th style={th}>Result</th><th style={th}>Time</th><th style={th}>Scope</th><th style={th}></th>
            </tr></thead>
            <tbody>
              {jobs.map((j) => (
                <tr key={j.jobId} data-testid={`job-${j.jobId}`}>
                  <td style={td}>{new Date(j.startedAt).toLocaleString('en-IN')}</td>
                  <td style={td}>{j.kind === 'CatalogImport' ? 'Catalog import' : 'Catalog export'}{j.fileName ? <><br /><small>{j.fileName}</small></> : null}</td>
                  <td style={td}>{j.status}{j.error ? <><br /><small style={{ color: 'var(--rs-danger)' }}>{j.error}</small></> : null}</td>
                  <td style={td}>{j.requestedBy}</td>
                  <td style={td}>{j.totalRows}</td>
                  <td style={td}>{j.kind === 'CatalogImport'
                    ? `${j.importedRows} imported · ${j.alreadyImportedRows} already there · ${j.rejectedRows} not imported`
                    : `${j.exportedRows} exported`}</td>
                  <td style={td}>{(j.durationMs / 1000).toFixed(1)} s</td>
                  <td style={td}><small>{j.scopeLabel}</small></td>
                  <td style={td}>{j.kind === 'CatalogImport' && j.rejectedRows > 0 && (
                    <button type="button" onClick={() => void open(j.jobId)}>Rejection log</button>
                  )}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </ScrollBox>
      )}
      {detail && (
        <section aria-label="Rejection log" style={{ marginTop: 18 }}>
          <div style={{ display: 'flex', gap: 10, alignItems: 'center' }}>
            <h3 style={{ fontSize: 16, margin: 0 }}>Rows not imported · {detail.fileName ?? detail.jobId.slice(0, 8)} · {detail.rejections.length}</h3>
            <ExportCsvButton path={`/bulk-jobs/${detail.jobId}/rejections`} fallbackFileName={`rejections-${detail.jobId.slice(0, 8)}.csv`} />
          </div>
          <ScrollBox>
            <table style={{ borderCollapse: 'collapse', width: '100%', marginTop: 8 }}>
              <thead><tr><th style={th}>Row</th><th style={th}>SKU</th><th style={th}>Product code</th><th style={th}>Reason</th></tr></thead>
              <tbody>
                {detail.rejections.map((r) => (
                  <tr key={r.rowNumber}>
                    <td style={td}>{r.rowNumber}</td><td style={td}>{r.sku ?? ''}</td><td style={td}>{r.productCode ?? ''}</td><td style={td}>{r.reason}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </ScrollBox>
        </section>
      )}
    </div>
  );
}
