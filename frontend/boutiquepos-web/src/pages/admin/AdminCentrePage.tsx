// W5.1-3 (W5.1-03; NR-22, NR-25; OPS-11, OPS-13, OPS-19, POS-18): the unified admin centre for an owner or manager.
//   - Find a record by its operation ID or correlation ID: status, safe error, and the corrective action for that
//     status. For a sale whose result was not recorded, the bill is checked by the same ID (saved / not saved /
//     still saving); a retry with the same ID returns the saved bill and cannot post a second one.
//   - What needs attention in the last 24 hours (failed, still running, not recorded), visible to this user only.
//   - Measured times: server posting time per type (p50 / p95 / slowest) and the times seen on this counter
//     (lookup, scan-to-cart, posting). No target is applied: none is approved.
//   - One place for the existing tools; each still checks its own permission on the server.
import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { useAuth } from '../../auth/useAuth';
import { getApiError } from '../../api/apiError';
import { operationsService, recordLink } from '../../services/operations/operationsService';
import { timingsService, type OperationTimings } from '../../services/operations/timingsService';
import { clearPerf, perfStats, type PerfStats } from '../../services/operations/perfLog';
import { checkPendingSale, pendingSaleText } from '../../services/billing/pendingSale';
import type { OperationItem, OperationStatus } from '../../types/operations';
import { buildService, type BuildIdentity } from '../../services/system/buildService';

const ms = (n: number | null | undefined) => (n == null ? '-' : n >= 1000 ? `${(n / 1000).toFixed(2)} s` : `${n} ms`);
const KIND_NAME: Record<PerfStats['kind'], string> = { lookup: 'Item lookup', scanToCart: 'Scan to cart', posting: 'Bill posting' };

/** What to do for an operation in this status (the corrective action shown next to it). */
export function correctiveAction(item: OperationItem): string {
  switch (item.status) {
    case 'Posted':
      return 'Saved. Open the record; do not enter it again.';
    case 'Failed':
      return `Not saved${item.errorMessage ? `: ${item.errorMessage}` : ''}. Fix the reason, then enter it again.`;
    case 'Pending':
      return 'Still running or just stopped. Check again in a minute before doing anything.';
    case 'Uncertain':
      return item.operationType === 'CompleteSale'
        ? 'The result was not recorded. Check the bill by this ID below. Sending it again from the counter uses the same ID, so a saved bill is returned and never posted twice.'
        : 'The result was not recorded and nothing was posted with this ID. It is safe to send it again with the same ID.';
  }
}

const box: React.CSSProperties = { background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', marginBottom: '14px' };
const th: React.CSSProperties = { textAlign: 'left', padding: '4px 8px', borderBottom: '1px solid var(--rs-neutral-300)', fontSize: '12px' };
const td: React.CSSProperties = { padding: '4px 8px', borderBottom: '1px solid var(--rs-neutral-200, #e5e7eb)', fontSize: '12px' };

export default function AdminCentrePage() {
  const { user } = useAuth();
  const isOwner = user?.role === 'BoutiqueOwner' || user?.role === 'SuperAdmin';

  const [key, setKey] = useState(() => new URLSearchParams(window.location.search).get('key') ?? '');
  const [found, setFound] = useState<OperationItem[] | null>(null);
  const [findError, setFindError] = useState<string | null>(null);
  const [billCheck, setBillCheck] = useState<string | null>(null);
  const [counts, setCounts] = useState<Partial<Record<OperationStatus, number>> | null>(null);
  const [timings, setTimings] = useState<OperationTimings | null>(null);
  const [timingsError, setTimingsError] = useState<string | null>(null);
  const [local, setLocal] = useState<PerfStats[]>(() => perfStats());
  const [build, setBuild] = useState<BuildIdentity | null>(null);

  const find = async () => {
    const s = key.trim();
    setFound(null); setFindError(null); setBillCheck(null);
    if (!s) return;
    try {
      const { data } = await operationsService.list({ search: s, page: 1, pageSize: 10 });
      setFound(data.items);
    } catch (err) {
      setFindError(getApiError(err, 'Could not look up this ID.').message);
    }
  };

  const checkBill = async (operationKey: string) => {
    setBillCheck('Checking…');
    setBillCheck(pendingSaleText(await checkPendingSale(operationKey)));
  };

  useEffect(() => {
    const since = new Date(Date.now() - 24 * 3600 * 1000).toISOString();
    const statuses: OperationStatus[] = ['Failed', 'Pending', 'Uncertain'];
    Promise.all(statuses.map((st) => operationsService.list({ from: since, status: st, page: 1, pageSize: 1 })
      .then((r) => [st, r.data.totalCount] as const)))
      .then((pairs) => setCounts(Object.fromEntries(pairs)))
      .catch(() => setCounts(null));
    buildService.get().then(setBuild);
    timingsService.get({})
      .then((r) => setTimings(r.data))
      .catch((err) => setTimingsError(getApiError(err, 'Could not load the posting times.').message));
    if (key.trim()) void find();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  return (
    <div style={{ padding: '24px', maxWidth: '1200px' }}>
      <h1 style={{ margin: '0 0 4px' }}>Admin centre</h1>
      <p style={{ margin: '0 0 16px', color: 'var(--rs-neutral-600)', fontSize: '13px' }}>
        Find a record, see what needs attention, and check measured times. You see only the shops you are allowed to see.
      </p>

      <section style={box} aria-label="Find a record">
        <h2 style={{ fontSize: '15px', margin: '0 0 8px' }}>Find a record</h2>
        <form onSubmit={(e) => { e.preventDefault(); void find(); }} style={{ display: 'flex', gap: '8px' }}>
          <input aria-label="Operation ID or correlation ID" placeholder="Operation ID or correlation ID" value={key}
            onChange={(e) => setKey(e.target.value)} style={{ flex: 1, padding: '6px 8px', fontFamily: 'monospace' }} />
          <button type="submit">Find</button>
        </form>
        {findError && <p role="alert" style={{ color: 'var(--rs-danger)', fontSize: '12px' }}>{findError}</p>}
        {found && found.length === 0 && <p data-testid="admin-find-none" style={{ fontSize: '13px' }}>No operation with this ID is visible to you.</p>}
        {found && found.map((it) => {
          const link = recordLink(it.recordKind, it.recordId);
          return (
            <div key={`${it.operationType}-${it.operationKey}`} data-testid="admin-find-result" style={{ borderTop: '1px solid var(--rs-neutral-300)', marginTop: '8px', paddingTop: '8px', fontSize: '13px' }}>
              <div><strong>{it.typeName}</strong> · <strong data-testid="admin-find-status">{it.status}</strong> · tries {it.attemptCount}
                {it.shopName ? ` · ${it.shopName}` : ''}{it.counterName ? ` / ${it.counterName}` : ''}{it.userName ? ` · ${it.userName}` : ''}</div>
              {it.reference && <div>{it.reference}</div>}
              {it.errorCode && <div style={{ color: 'var(--rs-danger)' }}>Error {it.errorCode}{it.correlationId ? ` · correlation ${it.correlationId}` : ''}</div>}
              <div data-testid="admin-find-action" style={{ marginTop: '4px' }}>{correctiveAction(it)}</div>
              <div style={{ display: 'flex', gap: '8px', marginTop: '4px' }}>
                {link && <Link to={link}>Open the record</Link>}
                {it.status === 'Pending' && <button type="button" onClick={() => void find()}>Check again</button>}
                {it.status === 'Uncertain' && it.operationType === 'CompleteSale' && (
                  <button type="button" data-testid="admin-check-bill" onClick={() => void checkBill(it.operationKey)}>Check the bill by this ID</button>
                )}
              </div>
            </div>
          );
        })}
        {billCheck && <p role="status" data-testid="admin-bill-check" style={{ fontSize: '13px' }}>{billCheck}</p>}
      </section>

      <section style={box} aria-label="Needs attention">
        <h2 style={{ fontSize: '15px', margin: '0 0 8px' }}>Needs attention (last 24 hours)</h2>
        {counts ? (
          <p data-testid="admin-attention" style={{ fontSize: '13px', margin: 0 }}>
            Failed <strong>{counts.Failed ?? 0}</strong> · Still running <strong>{counts.Pending ?? 0}</strong> · Not recorded <strong>{counts.Uncertain ?? 0}</strong>
            {' · '}<Link to="/operations">Open operation status</Link>
          </p>
        ) : <p style={{ fontSize: '13px', margin: 0 }}>Not loaded.</p>}
      </section>

      <section style={box} aria-label="Posting times">
        <h2 style={{ fontSize: '15px', margin: '0 0 4px' }}>Posting times on the server (last 24 hours)</h2>
        {timingsError && <p role="alert" style={{ color: 'var(--rs-danger)', fontSize: '12px' }}>{timingsError}</p>}
        {timings && (
          <>
            <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '0 0 6px' }}>
              {timings.basis} {timings.target}{timings.limitedToYourShops ? ' Only your shops are included.' : ''}{timings.truncated ? ' Only the newest 20,000 attempts were used.' : ''}
            </p>
            <table data-testid="admin-timings" style={{ borderCollapse: 'collapse', width: '100%' }}>
              <thead><tr>{['Type', 'Attempts', 'Saved', 'Failed', 'Running', 'Not recorded', 'Retried', 'Timed', 'p50', 'p95', 'Slowest'].map((h) => <th key={h} style={th}>{h}</th>)}</tr></thead>
              <tbody>
                {timings.rows.length === 0 && <tr><td style={td} colSpan={11}>No postings in this period.</td></tr>}
                {timings.rows.map((r) => (
                  <tr key={r.operationType}>
                    <td style={td}>{r.typeName}</td><td style={td}>{r.attempts}</td><td style={td}>{r.posted}</td><td style={td}>{r.failed}</td>
                    <td style={td}>{r.pending}</td><td style={td}>{r.uncertain}</td><td style={td}>{r.retried}</td><td style={td}>{r.timed}</td>
                    <td style={td}>{ms(r.p50Ms)}</td><td style={td}>{ms(r.p95Ms)}</td><td style={td}>{ms(r.maxMs)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </>
        )}
      </section>

      <section style={box} aria-label="Times on this counter">
        <h2 style={{ fontSize: '15px', margin: '0 0 4px' }}>Times on this counter (this browser session)</h2>
        <p style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', margin: '0 0 6px' }}>
          Measured in this browser as the cashier waits, network included. No target is applied: none is approved.
        </p>
        <table data-testid="admin-local-times" style={{ borderCollapse: 'collapse', width: '100%' }}>
          <thead><tr>{['Measure', 'Count', 'Failed', 'p50', 'p95', 'Slowest'].map((h) => <th key={h} style={th}>{h}</th>)}</tr></thead>
          <tbody>
            {local.map((s) => (
              <tr key={s.kind}>
                <td style={td}>{KIND_NAME[s.kind]}</td><td style={td}>{s.count}</td><td style={td}>{s.failed}</td>
                <td style={td}>{ms(s.p50)}</td><td style={td}>{ms(s.p95)}</td><td style={td}>{ms(s.max)}</td>
              </tr>
            ))}
          </tbody>
        </table>
        <div style={{ display: 'flex', gap: '8px', marginTop: '6px' }}>
          <button type="button" onClick={() => setLocal(perfStats())}>Refresh</button>
          <button type="button" onClick={() => { clearPerf(); setLocal(perfStats()); }}>Clear</button>
        </div>
      </section>

      <section style={box} aria-label="This build">
        <h2 style={{ fontSize: '15px', margin: '0 0 4px' }}>This build</h2>
        <p data-testid="admin-build" style={{ margin: 0, fontSize: '13px' }}>
          {build
            ? <>Server source revision <code title={build.revision}>{build.revision === 'unknown' ? 'unknown' : build.revision.slice(0, 12)}</code> · {build.environment}</>
            : 'The server build could not be read.'}
        </p>
        <p style={{ margin: '4px 0 0', fontSize: '12px', color: 'var(--rs-neutral-600, #4b5563)' }}>
          On the first trading day this must be the tested release commit (cutover checklist).
        </p>
      </section>

      <section style={box} aria-label="Tools">
        <h2 style={{ fontSize: '15px', margin: '0 0 8px' }}>Tools</h2>
        <ul style={{ margin: 0, paddingLeft: '18px', fontSize: '13px', lineHeight: 1.8 }}>
          <li><Link to="/operations">Operation status</Link> - every keyed posting with its result</li>
          <li><Link to="/counter">Counter (full screen)</Link> - counter keys: F1 on the counter</li>
          <li><Link to="/print/test">Test print</Link> - a sample marked "not a bill"; posts nothing</li>
          <li><Link to="/admin/devices">Scanners &amp; printers</Link> - device profiles and recorded tests</li>
          <li><Link to="/devices/scanner-test">Scanner test</Link> - what the scanner sends; nothing is saved</li>
          <li><Link to="/admin/organization">Shops &amp; counters</Link></li>
          <li><Link to="/settings">Settings</Link></li>
          <li><Link to="/bulk-jobs">Import / export jobs</Link></li>
          {isOwner && <li><Link to="/admin/staff-access">Staff access</Link></li>}
          {isOwner && <li><Link to="/admin/support-access">Support access</Link></li>}
          {isOwner && <li><Link to="/admin/backup">Backup &amp; diagnostics</Link></li>}
          {isOwner && <li><Link to="/audit-log">Audit log</Link></li>}
        </ul>
      </section>
    </div>
  );
}
