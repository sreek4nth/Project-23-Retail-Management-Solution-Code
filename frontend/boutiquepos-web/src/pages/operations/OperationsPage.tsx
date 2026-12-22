// W2 slice 7 (check W2-08; OPS-01..06, OPS-12, OPS-16): operation status. Shows whether a sale,
// return, exchange, purchase return or supplier payment was posted, failed, is still pending, or
// has an uncertain result, with its reference, safe error and correlation ID. A cashier sees own
// operations; the server decides what each user may see.
import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { getApiError } from '../../api/apiError';
import { dayRange, operationsService, OPERATION_TYPES, recordLink } from '../../services/operations/operationsService';
import type { OperationItem, OperationStatus } from '../../types/operations';
import { ScrollBox } from '../../components/common/StateNotices';

const STATUS_COLOR: Record<OperationStatus, string> = {
  Posted: 'var(--rs-success, #15803d)',
  Failed: 'var(--rs-danger, #b91c1c)',
  Pending: 'var(--rs-neutral-600, #4b5563)',
  Uncertain: '#b45309',
};

const time = (iso: string) => new Date(iso).toLocaleString('en-IN', { dateStyle: 'medium', timeStyle: 'short' });

export default function OperationsPage() {
  const [items, setItems] = useState<OperationItem[]>([]);
  const [total, setTotal] = useState(0);
  const [page, setPage] = useState(1);
  const [fromDay, setFromDay] = useState('');
  const [toDay, setToDay] = useState('');
  const [status, setStatus] = useState<OperationStatus | ''>('');
  const [type, setType] = useState('');
  // W4 slice 8: "Check status" links open this page with ?key=<operation ID>.
  const [search, setSearch] = useState(() => new URLSearchParams(window.location.search).get('key') ?? '');
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const pageSize = 25;

  const load = async (toPage: number) => {
    setLoading(true);
    setError(null);
    try {
      const { data } = await operationsService.list({
        ...dayRange(fromDay || undefined, toDay || undefined),
        status: status || undefined,
        operationType: type || undefined,
        search: search.trim() || undefined,
        page: toPage,
        pageSize,
      });
      setItems(data.items);
      setTotal(data.totalCount);
      setPage(toPage);
    } catch (err) {
      setError(getApiError(err, 'Could not load operations.').message);
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => { void load(1); }, []); // eslint-disable-line react-hooks/exhaustive-deps

  return (
    <div style={{ padding: '24px', maxWidth: '1200px' }}>
      <h1 style={{ margin: '0 0 4px' }}>Operation status</h1>
      <p style={{ margin: '0 0 16px', color: 'var(--rs-neutral-600)', fontSize: '13px' }}>
        Check whether a bill, return or payment was saved before entering it again.
      </p>

      <form
        onSubmit={(e) => { e.preventDefault(); void load(1); }}
        style={{ display: 'flex', gap: '10px', flexWrap: 'wrap', alignItems: 'flex-end', marginBottom: '16px' }}
      >
        <label>From<br /><input type="date" aria-label="From date" value={fromDay} onChange={(e) => setFromDay(e.target.value)} /></label>
        <label>To<br /><input type="date" aria-label="To date" value={toDay} onChange={(e) => setToDay(e.target.value)} /></label>
        <label>Status<br />
          <select aria-label="Status" value={status} onChange={(e) => setStatus(e.target.value as OperationStatus | '')}>
            <option value="">All</option>
            <option value="Posted">Posted</option>
            <option value="Failed">Failed</option>
            <option value="Pending">Pending</option>
            <option value="Uncertain">Uncertain</option>
          </select>
        </label>
        <label>Type<br />
          <select aria-label="Type" value={type} onChange={(e) => setType(e.target.value)}>
            <option value="">All</option>
            {OPERATION_TYPES.map((t) => <option key={t.value} value={t.value}>{t.label}</option>)}
          </select>
        </label>
        <label style={{ flex: 1, minWidth: '220px' }}>Operation key or correlation ID<br />
          <input aria-label="Operation key or correlation ID" style={{ width: '100%' }} value={search} onChange={(e) => setSearch(e.target.value)} />
        </label>
        <button type="submit" className="rms-button">Show</button>
      </form>

      {error && <div role="alert" style={{ color: 'var(--rs-danger)', marginBottom: '12px' }}>{error}</div>}
      {loading ? <p>Loading…</p> : items.length === 0 ? <p>No operations found.</p> : (
        <>
          {/* W4 slice 9a (F-07): on a narrow screen the table scrolls sideways instead of being cut off. */}
          <ScrollBox><table className="rms-data-table" style={{ width: '100%', borderCollapse: 'collapse', fontSize: '13px' }}>
            <thead>
              <tr style={{ textAlign: 'left' }}>
                <th>Time</th><th>Type</th><th>Status</th><th>Result</th><th>By / where</th><th>Trace</th>
              </tr>
            </thead>
            <tbody>
              {items.map((o) => {
                const link = o.status === 'Posted' ? recordLink(o.recordKind, o.recordId) : null;
                return (
                  <tr key={`${o.operationType}-${o.operationKey}`} data-testid={`operation-${o.operationKey}`}
                    style={{ borderTop: '1px solid var(--rs-neutral-200)', verticalAlign: 'top' }}>
                    <td>{time(o.lastAttemptAt)}{o.attemptCount > 1 && <><br /><small>{o.attemptCount} tries</small></>}</td>
                    <td>{o.typeName}</td>
                    <td>
                      <strong style={{ color: STATUS_COLOR[o.status] }}>{o.status}</strong>
                      <br /><small>{o.guidance}</small>
                    </td>
                    <td>
                      {o.reference && (link ? <Link to={link}>{o.reference}</Link> : o.reference)}
                      {o.approvals.map((a) => <div key={a}><small>{a}</small></div>)}
                      {o.errorMessage && <div style={{ color: 'var(--rs-danger)' }}>{o.errorMessage}</div>}
                      {o.errorCode && <small>Code: {o.errorCode}</small>}
                    </td>
                    <td>
                      {o.userName ?? '—'}
                      {(o.shopName || o.counterName) && <><br /><small>{[o.shopName, o.counterName].filter(Boolean).join(' · ')}</small></>}
                    </td>
                    <td style={{ fontFamily: 'monospace', fontSize: '11px', wordBreak: 'break-all', maxWidth: '220px' }}>
                      Key: {o.operationKey}
                      {o.correlationId && <><br />ID: {o.correlationId}</>}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table></ScrollBox>
          <div style={{ display: 'flex', gap: '8px', alignItems: 'center', marginTop: '12px' }}>
            <button type="button" className="rms-button" disabled={page <= 1} onClick={() => void load(page - 1)}>Previous</button>
            <span>Page {page} of {Math.max(1, Math.ceil(total / pageSize))} · {total} operations</span>
            <button type="button" className="rms-button" disabled={page * pageSize >= total} onClick={() => void load(page + 1)}>Next</button>
          </div>
        </>
      )}
    </div>
  );
}
