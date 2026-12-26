// W5 slice 6 (W5-07; ADM-18, OPS-18, OPS-20): backup status from recorded evidence only, and the redacted diagnostic
// file. The owner records each backup run and restore test from the scripts' output (time, size, SHA-256); the status
// never says recovery is verified until a restore test of the latest backup is recorded as succeeded.
import { useCallback, useEffect, useState } from 'react';
import { useAuth } from '../../auth/useAuth';
import { getApiError } from '../../api/apiError';
import { DeniedNotice, LoadingNotice, ScrollBox } from '../../components/common/StateNotices';
import { adminOpsService } from '../../services/adminOps/adminOpsService';
import type { BackupOverview, RecordBackupInput } from '../../types/adminOps';

const when = (iso: string | null) => (iso ? new Date(iso).toLocaleString('en-IN') : '—');
const stateText: Record<string, string> = {
  NoEvidence: 'No backup recorded',
  NoPolicy: 'Backups recorded (no approved policy)',
  OnSchedule: 'Within the approved policy',
  Overdue: 'Overdue against the approved policy',
};
const restoreText: Record<string, string> = {
  Verified: 'Latest backup restore-tested',
  OlderOnly: 'Only an older backup restore-tested',
  None: 'Recovery not verified',
};
const th: React.CSSProperties = { textAlign: 'left', padding: '6px 8px', borderBottom: '1px solid var(--rs-neutral-300)', fontSize: 12 };
const td: React.CSSProperties = { padding: '6px 8px', borderBottom: '1px solid var(--rs-neutral-200)', fontSize: 13, verticalAlign: 'top' };
const box: React.CSSProperties = { border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: 10 };

const localNow = () => {
  const d = new Date();
  d.setSeconds(0, 0);
  return new Date(d.getTime() - d.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
};

// W5-7: a pasted script line may carry its label ("SHA-256:  e46a…"); keep only the value. The server still checks 64 hex.
const cleanSha = (s: string) => s.trim().replace(/^sha-?256\s*:?\s*/i, '').trim().toLowerCase();

// W6-2: the .json receipt Backup-BoutiquePOS.ps1 writes next to each backup. Filling the form from it saves copying
// the size and SHA-256 by hand. Nothing in the receipt is a password; the copy path is not stored.
export interface BackupReceipt { file?: string; ranAtUtc?: string; sizeBytes?: number; sha256?: string; copyVerified?: boolean }
// W6-5: the "How" text follows "What" while it is still one of the two default texts (a typed text is kept).
const DEFAULT_METHOD: Record<string, string> = { Backup: 'Backup script (pg_dump)', RestoreTest: 'Restore script (psql)' };
export function withKind<T extends { kind: string; method: string }>(form: T, kind: T['kind']): T {
  const isDefault = form.method.trim() === '' || Object.values(DEFAULT_METHOD).includes(form.method.trim());
  return { ...form, kind, method: isDefault ? (DEFAULT_METHOD[kind] ?? form.method) : form.method };
}

export function receiptFields(text: string): { ranAt: string; sizeBytes: string; sha256: string; method: string; notes: string } | null {
  let r: BackupReceipt;
  try { r = JSON.parse(text.replace(/^\uFEFF/, '')) as BackupReceipt; } catch { return null; }
  if (!r || typeof r.sha256 !== 'string' || !/^[0-9a-f]{64}$/i.test(r.sha256) || typeof r.ranAtUtc !== 'string') return null;
  const at = new Date(`${r.ranAtUtc.trim().replace(' ', 'T')}:00Z`);
  if (Number.isNaN(at.getTime())) return null;
  const local = new Date(at.getTime() - at.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
  return {
    ranAt: local,
    sizeBytes: typeof r.sizeBytes === 'number' ? String(r.sizeBytes) : '',
    sha256: r.sha256.toLowerCase(),
    method: r.copyVerified ? 'Backup script (pg_dump) + checked second copy' : 'Backup script (pg_dump)',
    notes: r.file ? `Receipt ${r.file}` : '',
  };
}

export default function BackupDiagnosticsPage() {
  const { user } = useAuth();
  const isOwner = user?.role === 'BoutiqueOwner' || user?.role === 'SuperAdmin';
  const [data, setData] = useState<BackupOverview | null>(null);
  const [error, setError] = useState('');
  const [message, setMessage] = useState('');
  const [busy, setBusy] = useState(false);
  const [form, setForm] = useState({
    kind: 'Backup' as RecordBackupInput['kind'], outcome: 'Succeeded' as RecordBackupInput['outcome'], ranAt: localNow(),
    method: 'Backup script (pg_dump)', sizeBytes: '', sha256: '', restoredSha256: '', notes: '',
  });

  const load = useCallback(async () => {
    setError('');
    try {
      setData(await adminOpsService.backup());
    } catch (err) {
      setError(getApiError(err, 'Could not load the backup records.').message);
    }
  }, []);
  useEffect(() => { if (isOwner) void load(); }, [isOwner, load]);

  const goodBackups = (data?.records ?? []).filter((r) => r.kind === 'Backup' && r.outcome === 'Succeeded' && r.sha256);

  const save = async () => {
    setBusy(true);
    setError('');
    setMessage('');
    try {
      const input: RecordBackupInput = {
        kind: form.kind, outcome: form.outcome, ranAt: new Date(form.ranAt).toISOString(), method: form.method.trim(),
        sizeBytes: form.kind === 'Backup' && form.sizeBytes ? Number(form.sizeBytes) : undefined,
        sha256: form.kind === 'Backup' && cleanSha(form.sha256) ? cleanSha(form.sha256) : undefined,
        restoredSha256: form.kind === 'RestoreTest' && form.restoredSha256 ? form.restoredSha256 : undefined,
        notes: form.notes.trim() || undefined,
      };
      setData(await adminOpsService.record(input));
      setMessage(`${form.kind === 'Backup' ? 'Backup' : 'Restore test'} result recorded.`);
      setForm((f) => ({ ...f, sizeBytes: '', sha256: '', restoredSha256: '', notes: '' }));
    } catch (err) {
      setError(getApiError(err, 'The result could not be recorded.').message);
    } finally {
      setBusy(false);
    }
  };

  const fillFromReceipt = async (file: File | undefined) => {
    setError('');
    setMessage('');
    if (!file) return;
    const fields = receiptFields(await file.text());
    if (!fields) { setError('That file is not a backup receipt (.json written by the backup script).'); return; }
    setForm((f) => ({ ...f, kind: 'Backup', outcome: 'Succeeded', ...fields }));
    setMessage('Filled from the receipt. Check the values, then press Record.');
  };

  const download = async () => {
    setError('');
    setMessage('');
    try {
      await adminOpsService.downloadDiagnostics();
      setMessage('Diagnostic file downloaded (personal data and secrets removed).');
    } catch (err) {
      setError(getApiError(err, 'The diagnostic file could not be downloaded.').message);
    }
  };

  if (!isOwner) return <DeniedNotice message="Backup records and diagnostics are for the owner." />;

  const s = data?.status;
  return (
    <div style={{ padding: 'clamp(12px, 4vw, 24px)', maxWidth: 1100 }}>
      <h2 style={{ fontSize: 22, fontWeight: 700, margin: '0 0 4px 0' }}>Backup &amp; diagnostics</h2>
      <p style={{ fontSize: 13, color: 'var(--rs-neutral-600)', margin: '0 0 14px 0' }}>
        The status below comes only from the results recorded here. The system does not take or check backups itself.
      </p>
      {error && <div role="alert" style={{ color: 'var(--rs-danger)', margin: '8px 0' }}>{error}</div>}
      {message && <div role="status" style={{ color: 'var(--rs-success)', margin: '8px 0' }}>{message}</div>}
      {!data && !error && <LoadingNotice what="the backup records" />}

      {s && (
        <section aria-label="Backup status" style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(200px, 1fr))', gap: 10, marginBottom: 12 }}>
          <div data-testid="backup-state" style={box}>
            <div style={{ fontSize: 12, color: 'var(--rs-neutral-600)' }}>Backups</div>
            <strong>{stateText[s.state]}</strong>
            <div style={{ fontSize: 12 }}>Last good: {when(s.lastSucceededAt)}</div>
            {s.failedSinceLastSuccess && <div style={{ fontSize: 12, color: 'var(--rs-danger)' }}>Last attempt failed: {when(s.lastFailedAt)}</div>}
          </div>
          <div data-testid="restore-state" style={box}>
            <div style={{ fontSize: 12, color: 'var(--rs-neutral-600)' }}>Recovery</div>
            <strong style={{ color: s.restore === 'Verified' ? 'var(--rs-success)' : 'var(--rs-warning, #b45309)' }}>{restoreText[s.restore]}</strong>
            <div style={{ fontSize: 12 }}>Last restore test: {when(s.lastRestoreTestAt)}</div>
          </div>
          <div style={box}>
            <div style={{ fontSize: 12, color: 'var(--rs-neutral-600)' }}>Approved policy (Settings)</div>
            <strong>{s.frequency === 'not_set' ? 'Not set' : s.frequency}</strong>
            <div style={{ fontSize: 12 }}>Keep for: {s.retentionDays > 0 ? `${s.retentionDays} days` : 'not set'}</div>
          </div>
        </section>
      )}
      {s && <ul style={{ fontSize: 13, margin: '0 0 16px 18px' }}>{s.messages.map((m) => <li key={m}>{m}</li>)}</ul>}

      {data && (
        <section aria-label="Record a result" style={{ ...box, padding: 12, marginBottom: 16 }}>
          <h3 style={{ fontSize: 15, margin: '0 0 8px 0' }}>Record a result (copy it from the script's output)</h3>
          <label style={{ display: 'block', fontSize: 13, marginBottom: 8 }}>Fill from receipt (.json next to the backup){' '}
            <input aria-label="Fill from receipt" type="file" accept=".json,application/json" onChange={(e) => void fillFromReceipt(e.target.files?.[0])} />
          </label>
          <div style={{ display: 'flex', flexWrap: 'wrap', gap: 10, alignItems: 'end' }}>
            <label>What<br />
              <select aria-label="What" value={form.kind} onChange={(e) => setForm(withKind(form, e.target.value as RecordBackupInput['kind']))}>
                <option value="Backup">Backup run</option>
                <option value="RestoreTest">Restore test</option>
              </select>
            </label>
            <label>Result<br />
              <select aria-label="Result" value={form.outcome} onChange={(e) => setForm({ ...form, outcome: e.target.value as RecordBackupInput['outcome'] })}>
                <option value="Succeeded">Succeeded</option>
                <option value="Failed">Failed</option>
              </select>
            </label>
            <label>When it ran<br /><input aria-label="When it ran" type="datetime-local" value={form.ranAt} onChange={(e) => setForm({ ...form, ranAt: e.target.value })} /></label>
            <label>How<br /><input aria-label="How" value={form.method} maxLength={120} onChange={(e) => setForm({ ...form, method: e.target.value })} /></label>
            {form.kind === 'Backup' ? (
              <>
                <label>Size (bytes)<br /><input aria-label="Size (bytes)" inputMode="numeric" value={form.sizeBytes} onChange={(e) => setForm({ ...form, sizeBytes: e.target.value.replace(/\D/g, '') })} /></label>
                <label>SHA-256<br /><input aria-label="SHA-256" value={form.sha256} maxLength={100} size={40} onChange={(e) => setForm({ ...form, sha256: e.target.value })} /></label>
              </>
            ) : (
              <label>Backup restored<br />
                <select aria-label="Backup restored" value={form.restoredSha256} onChange={(e) => setForm({ ...form, restoredSha256: e.target.value })}>
                  <option value="">Choose…</option>
                  {goodBackups.map((b) => <option key={b.recordId} value={b.sha256!}>{when(b.ranAt)} · {b.sha256!.slice(0, 12)}…</option>)}
                </select>
              </label>
            )}
            <label>Note<br /><input aria-label="Note" value={form.notes} maxLength={500} onChange={(e) => setForm({ ...form, notes: e.target.value })} /></label>
            <button type="button" disabled={busy} onClick={() => void save()}>{busy ? 'Saving…' : 'Record'}</button>
          </div>
        </section>
      )}

      {data && data.records.length > 0 && (
        <ScrollBox>
          <table style={{ borderCollapse: 'collapse', width: '100%' }}>
            <thead><tr><th style={th}>Ran at</th><th style={th}>What</th><th style={th}>Result</th><th style={th}>How</th><th style={th}>Size / SHA-256</th><th style={th}>Recorded by</th></tr></thead>
            <tbody>
              {data.records.map((r) => (
                <tr key={r.recordId}>
                  <td style={td}>{when(r.ranAt)}</td>
                  <td style={td}>{r.kind === 'Backup' ? 'Backup' : 'Restore test'}</td>
                  <td style={td}>{r.outcome}</td>
                  <td style={td}>{r.method}{r.notes ? <><br /><small>{r.notes}</small></> : null}</td>
                  <td style={td}><small>{r.kind === 'Backup'
                    ? `${r.sizeBytes ?? '—'} bytes · ${r.sha256 ? r.sha256.slice(0, 16) + '…' : '—'}`
                    : `restored ${r.restoredSha256 ? r.restoredSha256.slice(0, 16) + '…' : '—'}`}</small></td>
                  <td style={td}>{r.recordedBy}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </ScrollBox>
      )}

      <section aria-label="Diagnostics" style={{ marginTop: 20 }}>
        <h3 style={{ fontSize: 15, margin: '0 0 6px 0' }}>Diagnostic file for support</h3>
        <p style={{ fontSize: 13, color: 'var(--rs-neutral-600)', margin: '0 0 8px 0' }}>
          Versions, database migrations, counts, recent failure codes, import/export jobs, backup status and settings.
          No names, e-mails, phone numbers, GSTINs, UPI IDs, amounts, notes, messages or secrets. Each download is recorded in the audit log.
        </p>
        <button type="button" onClick={() => void download()}>Download diagnostic file</button>
      </section>
    </div>
  );
}
